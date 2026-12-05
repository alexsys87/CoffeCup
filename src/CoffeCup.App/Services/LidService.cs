using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.App.ViewModels;

namespace CoffeCup.App.Services;

/// <summary>
/// "Work with the lid closed": closing the lid sleeps the laptop whatever programs ask for, so while the computer
/// is kept awake the lid action of the active power plan is set to "do nothing" and put back afterwards. The
/// original values are saved in the settings first, so a start after a crash restores them too. If the lid is
/// closed when keeping awake ends, the original action (sleep or hibernate) is carried out then.
/// </summary>
public sealed class LidService : LocalizedViewModel, IDisposable
{
    private const int HwndMessage = -3;
    private const uint DoNothing = 0;
    private const uint Sleep = 1;
    private const uint Hibernate = 2;
    private static readonly TimeSpan ActionDelay = TimeSpan.FromSeconds(3);

    private readonly SettingsService _settings;
    private readonly AwakeService _awake;
    private HwndSource? _window;
    private nint _notification;
    private bool _failed;

    public LidService(SettingsService settings, AwakeService awake)
    {
        _settings = settings;
        _awake = awake;
        LidPresent = PowerPlan.Capabilities().LidPresent;
        awake.StateChanged += (_, _) => Apply();
    }

    /// <summary>The computer has a lid switch (a laptop); the option is shown only then.</summary>
    public bool LidPresent { get; }

    /// <summary>The lid is closed now (known only after Windows reported it).</summary>
    public bool LidClosed { get; private set; }

    public bool IsOverridden => _settings.Settings.LidOverride != null;

    public string StatusText => _failed
        ? Loc.Get("Lid_Failed")
        : IsOverridden ? Loc.Get("Lid_Active") : _awake.Config.Power.KeepAwakeWithLidClosed ? Loc.Get("Lid_Waiting") : string.Empty;

    public void Start()
    {
        if (LidPresent && _window is null)
        {
            var parameters = new HwndSourceParameters("CoffeCup lid") { ParentWindow = HwndMessage, Width = 0, Height = 0, WindowStyle = 0 };
            _window = new HwndSource(parameters);
            _window.AddHook(WndProc);
            var guid = PowerPlan.LidSwitchStateChange;
            _notification = PowerPlan.RegisterPowerSettingNotification(_window.Handle, ref guid, 0);
        }

        Apply();
    }

    /// <summary>Changes or restores the lid action to match the current state. Cheap when nothing changes.</summary>
    public void Apply()
    {
        var want = LidPresent && _awake.Config.Power.KeepAwakeWithLidClosed && _awake.IsAwake;
        var saved = _settings.Settings.LidOverride;
        if (want)
        {
            var scheme = PowerPlan.ActiveScheme();
            if (saved != null && scheme != saved.Scheme)
            {
                // Another power plan was chosen meanwhile: the old one gets its value back, the new one is changed.
                Restore(performAction: false);
                saved = null;
            }

            if (saved is null && scheme is { } active && !_failed)
            {
                Override(active);
            }
        }
        else
        {
            _failed = false;
            if (saved != null)
            {
                Restore(performAction: true);
            }
        }

        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        if (_settings.Settings.LidOverride != null)
        {
            Restore(performAction: false);
        }

        if (_notification != 0)
        {
            PowerPlan.UnregisterPowerSettingNotification(_notification);
            _notification = 0;
        }

        _window?.Dispose();
        _window = null;
    }

    private void Override(Guid scheme)
    {
        if (PowerPlan.Read(scheme, PowerPlan.ButtonsSubgroup, PowerPlan.LidAction) is not { } original)
        {
            _failed = true;
            return;
        }

        // Saved before the change: a crash right after it still finds the original values.
        _settings.Settings.LidOverride = new LidOverride { Scheme = scheme, Ac = original.Ac, Dc = original.Dc };
        _settings.Save();
        if (!PowerPlan.Write(scheme, PowerPlan.ButtonsSubgroup, PowerPlan.LidAction, DoNothing, DoNothing))
        {
            _failed = true;
            PowerPlan.Write(scheme, PowerPlan.ButtonsSubgroup, PowerPlan.LidAction, original.Ac, original.Dc);
            _settings.Settings.LidOverride = null;
            _settings.Save();
        }
    }

    private void Restore(bool performAction)
    {
        var saved = _settings.Settings.LidOverride;
        if (saved is null)
        {
            return;
        }

        PowerPlan.Write(saved.Scheme, PowerPlan.ButtonsSubgroup, PowerPlan.LidAction, saved.Ac, saved.Dc);
        _settings.Settings.LidOverride = null;
        _settings.Save();

        // Windows applies the lid action only when the lid closes: a laptop closed meanwhile would stay on.
        var action = _awake.LastSample.OnBattery ? saved.Dc : saved.Ac;
        if (performAction && LidClosed && action is Sleep or Hibernate)
        {
            _ = Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(ActionDelay);
                if (LidClosed && !_awake.IsAwake)
                {
                    NativeMethods.SetSuspendState(action == Hibernate, false, false);
                }
            });
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == PowerPlan.WmPowerBroadcast && wParam == PowerPlan.PbtPowerSettingChange && lParam != 0)
        {
            // POWERBROADCAST_SETTING: GUID PowerSetting; DWORD DataLength; UCHAR Data[].
            var setting = Marshal.PtrToStructure<Guid>(lParam);
            if (setting == PowerPlan.LidSwitchStateChange && Marshal.ReadInt32(lParam, 16) >= 4)
            {
                LidClosed = Marshal.ReadInt32(lParam, 20) == 0;
                OnPropertyChanged(nameof(LidClosed));
            }
        }

        return 0;
    }
}
