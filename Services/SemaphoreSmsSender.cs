using System.Globalization;
using System.Text.Json;

namespace LaundryTrack.Services;

/// <summary>
/// Service responsible for dispatching automated SMS notifications to customers
/// via the Semaphore SMS API gateway (e.g., when laundry is ready for pickup).
/// </summary>
public sealed class SemaphoreSmsSender(IHttpClientFactory clients, IConfiguration configuration)
{
    /// <summary>
    /// Sends a "Ready for pickup" text alert to the customer's Philippine mobile number.
    /// </summary>
    /// <param name="phone">The customer's mobile number (supports 09..., +639..., or 639... formats).</param>
    /// <param name="message">The text body of the SMS alert.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A tuple indicating whether the message was successfully dispatched and explanatory detail.</returns>
    public async Task<(bool Sent, string Detail)> SendPickupReadyAsync(string? phone, string message, CancellationToken cancellationToken = default)
    {
        // Check if API key is configured in appsettings or environment
        var apiKey = configuration["Sms:Semaphore:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "SMS is not configured. Add Sms:Semaphore:ApiKey to the app environment.");
        }

        // Validate and normalize the recipient number
        var number = NormalizePhilippineNumber(phone);
        if (number is null)
        {
            return (false, "Customer has no valid Philippine mobile number; no SMS was sent.");
        }

        var values = new Dictionary<string, string>
        {
            ["apikey"] = apiKey,
            ["number"] = number,
            ["message"] = message
        };

        var senderName = configuration["Sms:Semaphore:SenderName"];
        if (!string.IsNullOrWhiteSpace(senderName))
        {
            values["sendername"] = senderName;
        }

        try
        {
            // Post payload to Semaphore's v4 messages endpoint
            using var response = await clients.CreateClient(nameof(SemaphoreSmsSender)).PostAsync(
                "https://api.semaphore.co/api/v4/messages", new FormUrlEncodedContent(values), cancellationToken);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return (false, $"SMS provider returned HTTP {(int)response.StatusCode}.");
            }

            // Inspect provider response for delivery acceptance
            using var json = JsonDocument.Parse(body);
            var entries = json.RootElement.ValueKind == JsonValueKind.Array
                ? json.RootElement.EnumerateArray()
                : Enumerable.Empty<JsonElement>();

            var first = entries.FirstOrDefault();
            if (first.ValueKind != JsonValueKind.Object ||
                (first.TryGetProperty("status", out var status) && status.GetString()?.Equals("failed", StringComparison.OrdinalIgnoreCase) == true))
            {
                return (false, "SMS provider did not accept the message.");
            }

            return (true, "SMS queued with the provider.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, "SMS could not be sent right now.");
        }
    }

    /// <summary>
    /// Normalizes Philippine mobile numbers into the standard 12-digit format (639XXXXXXXXX).
    /// </summary>
    /// <param name="phone">Raw phone input string.</param>
    /// <returns>Standardized number string, or null if invalid.</returns>
    private static string? NormalizePhilippineNumber(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;

        var digits = new string(phone.Where(char.IsDigit).ToArray());

        // Convert 09XXXXXXXXX -> 639XXXXXXXXX
        if (digits.StartsWith("09", StringComparison.Ordinal) && digits.Length == 11)
        {
            digits = "63" + digits[1..];
        }
        // Convert 9XXXXXXXXX -> 639XXXXXXXXX
        else if (digits.StartsWith('9') && digits.Length == 10)
        {
            digits = "63" + digits;
        }

        return digits.StartsWith("639", StringComparison.Ordinal) && digits.Length == 12 ? digits : null;
    }
}
