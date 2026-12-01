using System.Globalization;
using Notification.API.Services;
using Notification.Domain.Entities;

namespace Notification.API.Tests;

public class NotificationRendererTests : IDisposable
{
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly NotificationRenderer _renderer = new();

    public NotificationRendererTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _originalCulture;
    }

    private static OrderNotification CreateNotification(decimal orderTotal) => new()
    {
        Id = Guid.NewGuid(),
        OrderId = Guid.NewGuid(),
        CustomerId = Guid.NewGuid(),
        OrderTotal = orderTotal,
        CustomerEmail = "customer@example.com",
        CustomerName = "Valued Customer",
        Type = NotificationType.OrderConfirmation,
        Status = NotificationStatus.Pending,
        CreatedAt = new DateTime(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc)
    };

    [Fact]
    public void RenderNotification_OrderTotalInDollars_RendersDollarAmountInSubjectAndBody()
    {
        var (subject, body) = _renderer.RenderNotification(CreateNotification(149.99m));

        Assert.Equal("Order Confirmed — $149.99", subject);
        Assert.Contains("$149.99", body);
        Assert.DoesNotContain("$1.50", body);
    }

    [Theory]
    [InlineData("0", "$0.00")]
    [InlineData("1", "$1.00")]
    [InlineData("12345.67", "$12,345.67")]
    public void RenderNotification_EdgeCaseTotals_RenderCorrectly(string orderTotal, string expected)
    {
        var amount = decimal.Parse(orderTotal, CultureInfo.InvariantCulture);

        var (subject, body) = _renderer.RenderNotification(CreateNotification(amount));

        Assert.Equal($"Order Confirmed — {expected}", subject);
        Assert.Contains(expected, body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public void RenderNotification_NonUsHostCulture_StillRendersUsDollars(string cultureName)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

        var (subject, body) = _renderer.RenderNotification(CreateNotification(12345.67m));

        Assert.Equal("Order Confirmed — $12,345.67", subject);
        Assert.Contains("$12,345.67", body);
    }
}
