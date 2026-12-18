using System.Windows;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Web.WebView2.Core;
using LaundryTrack.Models;

namespace LaundryTrack.Desktop;

public partial class MainWindow : Window
{
    private WebApplication? _server;
    private Uri? _applicationUri;
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void ToggleMaximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            Browser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _server = await Program.CreateAppAsync(["--environment", "Development"], useEphemeralLocalPort: true);
            await _server.StartAsync();
            var address = _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(address)) throw new InvalidOperationException("Could not start the local LaundryTrack service.");
            _applicationUri = new Uri(address);
            Browser.Source = _applicationUri;
            LoadingPanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            var message = ex.Message.Contains("WebView2", StringComparison.OrdinalIgnoreCase) ||
                          ex.HResult == unchecked((int)0x8007007E)
                ? "LaundryTrack could not start because the Microsoft Edge WebView2 Runtime is missing or damaged. Install or repair the Evergreen WebView2 Runtime, then reopen LaundryTrack."
                : $"LaundryTrack could not start. Check that MySQL is running and configured.\n\n{ex.Message}";
            MessageBox.Show(message, "LaundryTrack startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsLaundryTrackMessageSource(e.Source))
            return;

        DesktopPickerRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<DesktopPickerRequest>(e.WebMessageAsJson, WebJsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (request is null ||
            request.Type != "open-location-picker" ||
            string.IsNullOrWhiteSpace(request.RequestId) ||
            request.Payload is null)
        {
            return;
        }

        var configuration = _server?.Services.GetRequiredService<IConfiguration>();
        var apiKey = configuration?["GoogleMapsDesktop:ApiKey"]?.Trim();
        var mapId = configuration?["GoogleMapsDesktop:MapId"]?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(mapId))
        {
            SendPickerResult(request.RequestId, error: "Configure GoogleMapsDesktop:ApiKey and GoogleMapsDesktop:MapId in appsettings.Local.json before using the map picker.");
            return;
        }

        var payload = request.Payload;
        if (payload.ShopLatitude is not double shopLatitude ||
            payload.ShopLongitude is not double shopLongitude ||
            !double.IsFinite(shopLatitude) ||
            !double.IsFinite(shopLongitude) ||
            shopLatitude is < -90 or > 90 ||
            shopLongitude is < -180 or > 180 ||
            !double.IsFinite(payload.RadiusKm) ||
            payload.RadiusKm <= 0 ||
            payload.RadiusKm > 100)
        {
            SendPickerResult(request.RequestId, error: "The active branch needs valid map coordinates and a valid delivery radius.");
            return;
        }

        try
        {
            var picker = new MapPickerWindow(
                apiKey,
                mapId,
                shopLatitude,
                shopLongitude,
                payload.RadiusKm,
                payload.Existing)
            {
                Owner = this
            };

            var confirmed = picker.ShowDialog() == true;
            SendPickerResult(
                request.RequestId,
                cancelled: !confirmed && picker.ErrorMessage is null,
                error: picker.ErrorMessage,
                location: confirmed ? picker.SelectedLocation : null);
        }
        catch (Exception ex)
        {
            SendPickerResult(request.RequestId, error: $"The map picker could not be opened: {ex.Message}");
        }
    }

    private bool IsLaundryTrackMessageSource(string source)
    {
        if (_applicationUri is null ||
            !Uri.TryCreate(source, UriKind.Absolute, out var messageUri))
            return false;

        return messageUri.Scheme == _applicationUri.Scheme &&
               messageUri.Host.Equals(_applicationUri.Host, StringComparison.OrdinalIgnoreCase) &&
               messageUri.Port == _applicationUri.Port;
    }

    private void SendPickerResult(
        string requestId,
        bool cancelled = false,
        string? error = null,
        CustomerLocationSelection? location = null)
    {
        if (Browser.CoreWebView2 is null)
            return;

        var response = JsonSerializer.Serialize(new
        {
            type = "location-picker-result",
            requestId,
            cancelled,
            error,
            location
        }, WebJsonOptions);
        Browser.CoreWebView2.PostWebMessageAsJson(response);
    }

    private sealed record DesktopPickerRequest(string Type, string RequestId, DesktopPickerPayload? Payload);

    private sealed record DesktopPickerPayload(
        double? ShopLatitude,
        double? ShopLongitude,
        double RadiusKm,
        CustomerLocationSelection? Existing);

    private async void OnClosed(object? sender, EventArgs e)
    {
        if (_server is null) return;
        await _server.StopAsync();
        await _server.DisposeAsync();
    }
}
