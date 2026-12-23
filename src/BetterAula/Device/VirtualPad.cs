using BetterAula.Core;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace BetterAula.Device;

internal interface IGamepad : IDisposable
{
    void Send(PadState state);
}

internal sealed class DriverMissingException() : Exception("The ViGEmBus driver isn't installed");

/// <summary>An Xbox 360 controller that Windows and games see as real, made by the ViGEmBus driver. Disposing unplugs it.</summary>
internal sealed class VirtualPad : IGamepad
{
    private readonly ViGEmClient client;
    private readonly IXbox360Controller pad;

    private VirtualPad(ViGEmClient client)
    {
        this.client = client;
        pad = client.CreateXbox360Controller();
        pad.AutoSubmitReport = false;
        pad.Connect();
    }

    public static VirtualPad Connect()
    {
        ViGEmClient client = OpenDriver();
        try { return new VirtualPad(client); }
        catch { client.Dispose(); throw; }
    }

    /// <summary>Whether the driver answers, without plugging in a controller.</summary>
    public static string DriverStatus()
    {
        try { OpenDriver().Dispose(); return "ready"; }
        catch (DriverMissingException error) { return error.Message; }
    }

    private static ViGEmClient OpenDriver()
    {
        try { return new ViGEmClient(); }
        catch (VigemBusNotFoundException) { throw new DriverMissingException(); }
    }

    public void Send(PadState state)
    {
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, state.LeftX);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, state.LeftY);
        pad.SetAxisValue(Xbox360Axis.RightThumbX, state.RightX);
        pad.SetAxisValue(Xbox360Axis.RightThumbY, state.RightY);
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, state.LeftTrigger);
        pad.SetSliderValue(Xbox360Slider.RightTrigger, state.RightTrigger);
        pad.SetButtonsFull((ushort)state.Buttons);
        pad.SubmitReport();
    }

    public void Dispose()
    {
        try { pad.Disconnect(); }
        finally { client.Dispose(); }
    }
}
