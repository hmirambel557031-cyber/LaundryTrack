using System.IO;
using System.Text.Json;
using System.Windows;
using LaundryTrack.Models;
using LaundryTrack.Services;
using Microsoft.Web.WebView2.Core;

namespace LaundryTrack.Desktop;

public partial class MapPickerWindow : Window
{
    private readonly string _apiKey;
    private readonly string _mapId;
    private readonly double _shopLatitude;
    private readonly double _shopLongitude;
    private readonly double _radiusKm;
    private readonly CustomerLocationSelection? _existing;
    private int _latestSequence = -1;
    private CustomerLocationSelection? _validatedSelection;

    public MapPickerWindow(
        string apiKey,
        string mapId,
        double shopLatitude,
        double shopLongitude,
        double radiusKm,
        CustomerLocationSelection? existing)
    {
        InitializeComponent();
        _apiKey = apiKey;
        _mapId = mapId;
        _shopLatitude = shopLatitude;
        _shopLongitude = shopLongitude;
        _radiusKm = radiusKm;
        _existing = existing;

        UnitText.Text = existing?.UnitNumber ?? "";
        LandmarkText.Text = existing?.Landmark ?? "";

        if (existing is not null)
            AcceptSelection(existing, existing.Latitude, existing.Longitude);
    }

    public CustomerLocationSelection? SelectedLocation { get; private set; }
    public string? ErrorMessage { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await MapBrowser.EnsureCoreWebView2Async();
            MapBrowser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            MapBrowser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            MapBrowser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

            var mapFolder = Path.Combine(AppContext.BaseDirectory, "MapPicker");
            var htmlFile = Path.Combine(mapFolder, "index.html");
            if (!File.Exists(htmlFile))
                throw new FileNotFoundException("The local Google Maps picker page is missing.", htmlFile);

            MapBrowser.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "laundrytrack-map.local",
                mapFolder,
                CoreWebView2HostResourceAccessKind.DenyCors);
            MapBrowser.CoreWebView2.Navigate("https://laundrytrack-map.local/index.html");
        }
        catch (Exception ex)
        {
            ErrorMessage = $"The map window could not start. Install or repair the Microsoft Edge WebView2 Runtime, then try again. Details: {ex.Message}";
            StatusText.Text = ErrorMessage;
            ConfirmButton.IsEnabled = false;
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var sourceUri) ||
            sourceUri.Scheme != Uri.UriSchemeHttps ||
            !sourceUri.Host.Equals("laundrytrack-map.local", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
            {
                SetInvalidStatus("The map sent an invalid response. Choose the address again.");
                return;
            }

            switch (typeElement.GetString())
            {
                case "ready":
                    SendInitialization();
                    break;
                case "pickerStatus":
                    StatusText.Text = ReadString(root, "message") ?? "";
                    break;
                case "selectionPending":
                    HandlePending(root);
                    break;
                case "locationSelected":
                    HandleSelection(root);
                    break;
                case "selectionError":
                    HandleSelectionError(root);
                    break;
            }
        }
        catch (JsonException)
        {
            SetInvalidStatus("The map sent unreadable data. Choose the address again.");
        }
    }

    private void SendInitialization()
    {
        var initialLocation = _existing is null
            ? null
            : new
            {
                address = _existing.Address,
                latitude = _existing.Latitude,
                longitude = _existing.Longitude,
                placeId = _existing.PlaceId
            };

        var message = JsonSerializer.Serialize(new
        {
            type = "initialize",
            apiKey = _apiKey,
            mapId = _mapId,
            shopLatitude = _shopLatitude,
            shopLongitude = _shopLongitude,
            radiusKm = _radiusKm,
            initialLocation
        });
        MapBrowser.CoreWebView2.PostWebMessageAsJson(message);
    }

    private void HandlePending(JsonElement root)
    {
        if (!TryReadSequence(root, out var sequence) || sequence <= _latestSequence)
            return;

        _latestSequence = sequence;
        _validatedSelection = null;
        ConfirmButton.IsEnabled = false;
        AddressText.Text = "Resolving the selected address…";
        DistanceText.Text = "";
    }

    private void HandleSelection(JsonElement root)
    {
        if (!TryReadSequence(root, out var sequence) || sequence < _latestSequence)
            return;
        _latestSequence = sequence;

        if (!TryReadDouble(root, "latitude", out var latitude) ||
            !TryReadDouble(root, "longitude", out var longitude))
        {
            SetInvalidStatus("The selected coordinates are invalid. Move the pin and try again.");
            return;
        }

        var address = ReadString(root, "address")?.Trim();
        var placeId = ReadString(root, "placeId")?.Trim();
        var selection = new CustomerLocationSelection(
            address ?? "",
            latitude,
            longitude,
            UnitText.Text.Trim(),
            LandmarkText.Text.Trim(),
            string.IsNullOrWhiteSpace(placeId) ? null : placeId);
        AcceptSelection(selection, latitude, longitude);
    }

    private void HandleSelectionError(JsonElement root)
    {
        if (!TryReadSequence(root, out var sequence) || sequence < _latestSequence)
            return;

        _latestSequence = sequence;
        _validatedSelection = null;
        ConfirmButton.IsEnabled = false;
        AddressText.Text = "Choose a location on the map.";
        DistanceText.Text = "";
        StatusText.Text = ReadString(root, "message") ?? "No address was found. Choose another map location.";
    }

    private void AcceptSelection(CustomerLocationSelection selection, double latitude, double longitude)
    {
        if (!GeoDistance.IsValidCoordinate(latitude, longitude))
        {
            SetInvalidStatus("The selected map coordinates are outside the valid range.");
            return;
        }

        if (string.IsNullOrWhiteSpace(selection.Address) || selection.Address.Length > 2000)
        {
            SetInvalidStatus("No valid street address was found. Search for an address or move the pin.");
            return;
        }

        var distance = GeoDistance.Kilometers(_shopLatitude, _shopLongitude, latitude, longitude);
        AddressText.Text = selection.Address;
        DistanceText.Text = $"Distance from shop: {distance:0.0} km · delivery radius: {_radiusKm:0.#} km";
        _validatedSelection = selection;
        ConfirmButton.IsEnabled = distance <= _radiusKm;
        StatusText.Text = ConfirmButton.IsEnabled
            ? ""
            : "This location is outside the delivery radius. Choose a closer address.";
    }

    private void SetInvalidStatus(string message)
    {
        _validatedSelection = null;
        ConfirmButton.IsEnabled = false;
        StatusText.Text = message;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_validatedSelection is null)
            return;

        var unit = UnitText.Text.Trim();
        var landmark = LandmarkText.Text.Trim();
        if (unit.Length > 100 || landmark.Length > 255)
        {
            StatusText.Text = "Unit number must be 100 characters or fewer; landmark notes must be 255 characters or fewer.";
            return;
        }

        if (!GeoDistance.IsValidCoordinate(_validatedSelection.Latitude, _validatedSelection.Longitude) ||
            GeoDistance.Kilometers(_shopLatitude, _shopLongitude, _validatedSelection.Latitude, _validatedSelection.Longitude) > _radiusKm)
        {
            SetInvalidStatus("This location is outside the delivery radius. Choose a closer address.");
            return;
        }

        SelectedLocation = _validatedSelection with
        {
            UnitNumber = unit,
            Landmark = landmark
        };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private static bool TryReadSequence(JsonElement root, out int sequence)
    {
        sequence = 0;
        return root.TryGetProperty("sequence", out var property) &&
               property.TryGetInt32(out sequence);
    }

    private static bool TryReadDouble(JsonElement root, string name, out double value)
    {
        value = 0;
        return root.TryGetProperty(name, out var property) &&
               property.TryGetDouble(out value) &&
               double.IsFinite(value);
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
}
