using Regis.Agent;

namespace Regis.Tests;

public sealed class TelephoneUsbTests
{
    [Fact]
    public void Seuls_les_telephones_autorises_en_USB_sont_retenus() =>
        Assert.Equal(["R58M123"], TelephoneUsb.Analyser(
            "List of devices attached\r\nR58M123\tdevice\r\nZY22\tunauthorized\r\n192.168.0.5:5555\tdevice\r\nemulator-5554\tdevice\r\n"));
}
