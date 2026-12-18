using LaundryTrack.Models;

namespace LaundryTrack.Services;

public static class DiscountRules
{
    public static bool HasPreviousOrders(long? customerId, string customerPhone, IReadOnlyList<Order> orders)
    {
        var normalizedPhone = NormalizePhone(customerPhone);
        return orders.Any(order =>
            (customerId.HasValue && order.CustomerId == customerId.Value) ||
            (normalizedPhone.Length > 0 && NormalizePhone(order.CustomerPhone) == normalizedPhone));
    }

    public static string? GetIneligibility(
        Discount discount,
        decimal subtotal,
        string service,
        string serviceUnit,
        decimal quantity,
        bool isFirstOrder,
        string customerPhone,
        IReadOnlyList<Order> orders,
        DateTime today)
    {
        if (discount.Status != "Active") return "Discount is inactive.";
        if (discount.StartsAt.HasValue && today.Date < discount.StartsAt.Value.Date)
            return $"Valid from {discount.StartsAt.Value:MMM d, yyyy}.";
        if (discount.EndsAt.HasValue && today.Date > discount.EndsAt.Value.Date)
            return $"Expired {discount.EndsAt.Value:MMM d, yyyy}.";
        if (discount.ValidDaysMask != 0 && (discount.ValidDaysMask & GetDayMask(today.DayOfWeek)) == 0)
            return "This discount is not valid today.";
        if (subtotal < discount.MinimumOrderAmount)
            return $"Minimum order is ₱{discount.MinimumOrderAmount:N2}.";
        if (quantity < discount.MinimumQuantity)
            return $"Minimum quantity is {discount.MinimumQuantity:0.##} units.";
        if (discount.MinimumWeightKg > 0)
        {
            if (!serviceUnit.Equals("kg", StringComparison.OrdinalIgnoreCase))
                return "This discount is only valid for services priced by kilogram.";
            if (quantity < discount.MinimumWeightKg)
                return $"Minimum weight is {discount.MinimumWeightKg:0.##} kg.";
        }
        if (discount.FirstOrderOnly && !isFirstOrder)
            return "Only valid on a customer's first order.";
        if (!string.IsNullOrEmpty(discount.EligibleService) &&
            !string.Equals(discount.EligibleService, service, StringComparison.OrdinalIgnoreCase))
            return $"Only valid for {discount.EligibleService}.";
        if (discount.UsageLimit.HasValue &&
            orders.Count(order => CodeMatches(order.DiscountCode, discount.Code)) >= discount.UsageLimit.Value)
            return "Usage limit reached.";
        if (discount.UsesPerCustomer.HasValue)
        {
            var normalizedPhone = NormalizePhone(customerPhone);
            if (normalizedPhone.Length == 0)
                return "A customer phone number is required to enforce this limit.";

            var customerUses = orders.Count(order =>
                CodeMatches(order.DiscountCode, discount.Code) &&
                NormalizePhone(order.CustomerPhone) == normalizedPhone);
            if (customerUses >= discount.UsesPerCustomer.Value)
                return "This customer has reached the discount's use limit.";
        }
        return null;
    }

    public static decimal CalculateAmount(Discount discount, decimal subtotal)
    {
        var amount = discount.Type == "Percent"
            ? decimal.Round(subtotal * discount.Value / 100, 2)
            : discount.Value;
        if (discount.Type == "Percent" && discount.MaximumDiscountAmount.HasValue)
            amount = Math.Min(amount, discount.MaximumDiscountAmount.Value);
        return Math.Min(subtotal, amount);
    }

    public static int GetDayMask(DayOfWeek day) => 1 << (((int)day + 6) % 7);

    private static bool CodeMatches(string? left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string NormalizePhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("63", StringComparison.Ordinal) && digits.Length == 12)
            return "0" + digits[2..];
        if (digits.Length == 10 && digits[0] == '9')
            return "0" + digits;
        return digits;
    }
}
