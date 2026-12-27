using System.Net;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Regis.Agent;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args.Where(a => a != "--appairer").ToArray(),
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot"),
});
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);

var dossier = builder.Configuration["dossier"]
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Regis");
Directory.CreateDirectory(dossier);
var port = builder.Configuration.GetValue("port", 8443);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => new Appairage(dossier, sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(new Boutons(dossier));
builder.Services.AddSingleton<Action<Bouton>>(Boutons.Lancer);
builder.Services.AddSingleton<IMicro, MicroWindows>();
builder.Services.AddSingleton<IMedia, MediaWindows>();
builder.Services.AddSingleton<Clavier.Envoi>(Clavier.EnvoyerWindows);
// Exécuté seulement au démarrage de Kestrel (pas par le serveur de test).
builder.WebHost.ConfigureKestrel(k =>
{
    var certificat = Certificats.ChargerOuCreer(dossier, Certificats.AdressesLocales());
    k.Limits.MaxRequestBodySize = 4096;
    // --ecoute 127.0.0.1 : limite l'écoute à une adresse (essais sur le PC seul).
    if (IPAddress.TryParse(builder.Configuration["ecoute"], out var adresse))
        k.Listen(adresse, port, o => o.UseHttps(certificat));
    else
        k.ListenAnyIP(port, o => o.UseHttps(certificat));
});

var app = builder.Build();
var appairage = app.Services.GetRequiredService<Appairage>();
var boutons = app.Services.GetRequiredService<Boutons>();
var micro = app.Services.GetRequiredService<IMicro>();
var media = app.Services.GetRequiredService<IMedia>();
boutons.CreerExempleSiAbsent();
const string Cookie = "__Host-regis";

app.Use(async (ctx, suivant) =>
{
    var entetes = ctx.Response.Headers;
    entetes.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    entetes.XContentTypeOptions = "nosniff";
    entetes["Referrer-Policy"] = "no-referrer";
    entetes.CacheControl = "no-store";

    // Toute requête qui agit doit venir de la page de Regis elle-même.
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
        && ctx.Request.Headers.Origin != $"https://{ctx.Request.Host}")
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    // Tout /api exige l'appareil appairé, sauf l'appairage lui-même.
    if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.Equals("/api/appairage")
        && !appairage.Autorise(ctx.Request.Cookies[Cookie]))
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    await suivant();
});
app.UseDefaultFiles();
app.UseStaticFiles();

// Certificat public de l'autorité, sans clé : téléchargeable avant l'appairage.
app.MapGet("/regis-ca.crt", () =>
{
    var chemin = Path.Combine(dossier, "regis-ca.crt");
    return File.Exists(chemin)
        ? Results.File(chemin, "application/x-x509-ca-cert", "regis-ca.crt")
        : Results.NotFound();
});

app.MapPost("/api/appairage", (DemandeAppairage demande, HttpContext ctx) =>
{
    if (appairage.Appairer(demande.Code) is not { } jeton)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    ctx.Response.Cookies.Append(Cookie, jeton, new CookieOptions
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = TimeSpan.FromDays(400),
    });
    app.Logger.LogWarning("Nouvel appareil appairé depuis {Adresse}.", ctx.Connection.RemoteIpAddress);
    return Results.NoContent();
});

// Le téléphone ne reçoit jamais les cibles.
app.MapGet("/api/boutons", () =>
{
    try
    {
        return Results.Ok(boutons.Lire().Select(b => new { b.Id, b.Libelle, b.Icone, b.Action }));
    }
    catch (InvalidDataException e)
    {
        app.Logger.LogError("{Message}", e.Message);
        return Results.Problem("Configuration invalide : voir la console du PC.");
    }
});

// Le téléphone n'envoie qu'un identifiant : ni chemin, ni commande, ni URL.
app.MapPost("/api/actions/{id}", (string id, Action<Bouton> lancer, Clavier.Envoi clavier) =>
{
    try
    {
        var bouton = boutons.Lire().FirstOrDefault(b => b.Id == id);
        if (bouton is null)
            return Results.NotFound();
        if (bouton.Touches is { } touches)
            Clavier.Envoyer(clavier, touches);
        else if (bouton.Action == "micro")
            micro.Basculer();
        else
            lancer(bouton);
        return Results.NoContent();
    }
    catch (Exception e)
    {
        app.Logger.LogError("Action « {Id} » en échec : {Message}", id, e.Message);
        return Results.Problem("Échec : voir la console du PC.");
    }
});

app.MapMixeur();
app.MapMedia();

// Canal en direct PC vers téléphone : prévient quand regis.json, l'état du micro ou Spotify change.
app.MapGet("/api/evenements", (HttpContext ctx) =>
{
    var jeton = ctx.Request.Cookies[Cookie];
    return TypedResults.ServerSentEvents(Suivre(jeton, ctx.RequestAborted));
});

async IAsyncEnumerable<SseItem<string>> Suivre(string? jeton, [EnumeratorCancellation] CancellationToken abandon)
{
    using var fin = CancellationTokenSource.CreateLinkedTokenSource(abandon, app.Lifetime.ApplicationStopping);
    DateTime? version = null;
    string? etatMicro = null;
    string? etatMedia = null;
    // Revérifie le jeton à chaque tour : un appareil remplacé est coupé.
    while (!fin.IsCancellationRequested && appairage.Autorise(jeton))
    {
        var actuelle = boutons.Version;
        var etat = micro.Coupe switch { true => "coupe", false => "actif", null => "absent" };
        if (actuelle != version)
            yield return new("", "boutons");
        if (etat != etatMicro)
            yield return new(etat, "micro");
        else if (actuelle == version)
            yield return new("", "battement");
        (version, etatMicro) = (actuelle, etat);
        var morceau = await RoutesMedia.Etat(media);
        if (morceau != etatMedia)
            yield return new(etatMedia = morceau, "media");
        try
        {
            // Moins d'une seconde, y compris pour un changement fait depuis Windows.
            await Task.Delay(TimeSpan.FromMilliseconds(500), fin.Token);
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
    }
}

// Ouvert avant le démarrage, pas dans ApplicationStarted : le serveur de test n'attend pas la fin de ce
// rappel, qui remplacerait alors un code ouvert entre-temps.
var code = args.Contains("--appairer") || !appairage.UnAppareilEstAppaire ? appairage.OuvrirCode() : null;

app.Lifetime.ApplicationStarted.Register(() =>
{
    var adresses = Certificats.AdressesLocales();
    Console.WriteLine($"Configuration : {boutons.Chemin}");
    foreach (var adresse in adresses)
        Console.WriteLine($"Page du téléphone : https://{adresse}:{port}");

    var ca = Path.Combine(dossier, "regis-ca.crt");
    if (File.Exists(ca))
    {
        using var certificat = Certificats.ChargerOuCreer(dossier, adresses);
        foreach (var adresse in adresses.Where(a => !Certificats.Couvre(certificat, a)))
            Console.WriteLine($"ATTENTION : {adresse} absente du certificat (voir README, « Changement d'adresse »).");
        Console.WriteLine($"Certificat à installer sur le téléphone : {ca}");
        Console.WriteLine($"Empreinte SHA-256 : {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ca)))}");
    }

    if (code is not null)
        Console.WriteLine($"Code d'appairage (5 minutes, 5 essais) : {code}");
    else
        Console.WriteLine("Un téléphone est appairé. Pour en appairer un autre : relancer avec --appairer.");
});

app.Run();

public sealed record DemandeAppairage(string? Code);

public partial class Program;
