using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;

namespace CoffeCup.App.ViewModels;

/// <summary>Web interface and API settings.</summary>
public sealed partial class WebAccessPageViewModel : LocalizedViewModel
{
    private readonly SettingsService _settings;
    private string _portText;
    private string _pin;

    public WebAccessPageViewModel(SettingsService settings, WebHostService web)
    {
        _settings = settings;
        Web = web;
        _portText = settings.Settings.Web.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _pin = settings.Settings.Web.Pin;
        web.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Urls));
            OnPropertyChanged(nameof(Examples));
        };
    }

    public WebHostService Web { get; }

    public bool Enabled
    {
        get => _settings.Settings.Web.Enabled;
        set
        {
            _settings.Settings.Web.Enabled = value;
            _ = ApplyAsync();
        }
    }

    public bool AllowLan
    {
        get => _settings.Settings.Web.AllowLan;
        set
        {
            _settings.Settings.Web.AllowLan = value;
            _ = ApplyAsync();
        }
    }

    public string PortText
    {
        get => _portText;
        set
        {
            _portText = value;
            if (int.TryParse(value, out var port) && port is >= 1024 and <= 65535 && port != _settings.Settings.Web.Port)
            {
                _settings.Settings.Web.Port = port;
                _ = ApplyAsync();
            }

            OnPropertyChanged(nameof(PortError));
        }
    }

    public string PortError => int.TryParse(_portText, out var p) && p is >= 1024 and <= 65535 ? string.Empty : Loc.Get("Web_BadPort");

    public string Pin
    {
        get => _pin;
        set
        {
            _pin = value;
            _settings.Settings.Web.Pin = value.Trim();
            _ = ApplyAsync();
        }
    }

    public IReadOnlyList<string> Urls => Web.Urls;

    /// <summary>Ready-to-copy calls for scripts.</summary>
    public string Examples
    {
        get
        {
            var url = (Web.FirstUrl.Length > 0 ? Web.FirstUrl : $"http://localhost:{_settings.Settings.Web.Port}/").TrimEnd('/');
            var pin = string.IsNullOrWhiteSpace(_settings.Settings.Web.Pin) ? string.Empty : $" -H \"X-Pin: {_settings.Settings.Web.Pin.Trim()}\"";
            var pyPin = string.IsNullOrWhiteSpace(_settings.Settings.Web.Pin) ? string.Empty : $", headers={{\"X-Pin\": \"{_settings.Settings.Web.Pin.Trim()}\"}}";
            return $"""
                curl{pin} {url}/api/status
                curl -X POST{pin} "{url}/api/timer?minutes=120"
                curl -X POST{pin} {url}/api/on
                curl -X POST{pin} {url}/api/off

                # Python: keep awake while a long download runs
                import requests
                requests.post("{url}/api/timer?minutes=180"{pyPin})
                ...
                requests.post("{url}/api/off"{pyPin})
                """;
        }
    }

    [RelayCommand]
    private void Open(string? url)
    {
        if (!string.IsNullOrEmpty(url ?? Web.FirstUrl))
        {
            Process.Start(new ProcessStartInfo(url ?? Web.FirstUrl) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void Copy(string? text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // The clipboard is busy; the user can try again.
            }
        }
    }

    private async Task ApplyAsync()
    {
        _settings.Save();
        await Web.ApplyAsync();
        OnPropertyChanged(string.Empty);
    }
}
