using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using BannerShop.Api.Controllers;
using BannerShop.Api.Models.Orders;
using BannerShop.Api.Services.Orders;
using BannerShop.Api.Services.Orders.Stripe;
using BannerShop.Api.Services.SystemSettings;
using BannerShop.Core.Entities;
using BannerShop.Core.Enums;
using BannerShop.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Stripe;
using ShopOrder = BannerShop.Core.Entities.Order;

var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("META_SMOKE_MYSQL")
    ?? throw new InvalidOperationException("Set META_SMOKE_MYSQL to a disposable fixture database."));
Check(connection.Database == "meta325fixture", "Use a disposable MariaDB database named meta325fixture.");
var options = new DbContextOptionsBuilder<BannerShopDbContext>()
    .UseMySql(connection.ConnectionString, new MariaDbServerVersion(new Version(11, 0)), o => o.EnableRetryOnFailure(3))
    .Options;

await using var db = new BannerShopDbContext(options);
Check(!(await db.Database.GetAppliedMigrationsAsync()).Any(), "Fixture database must be empty.");
await db.Database.MigrateAsync();
db.Users.Add(new User { Id = 325, Email = "meta-fixture@example.test" });
await db.SaveChangesAsync();

using var cache = new MemoryCache(new MemoryCacheOptions());
await new SystemSettingsService(db, cache).SetValueAsync("stripe_secret_key", "sk_live_fixture_not_a_real_key");
using var http = new HttpClient(new StripeFixture());
StripeConfiguration.StripeClient = new StripeClient(httpClient: new SystemNetHttpClient(http, maxNetworkRetries: 0));

async Task<ShopOrder> Order(string intent, decimal total = 199m, OrderType type = OrderType.CustomBanner,
                            OrderStatus status = OrderStatus.PendingPayment, bool deleted = false)
{
    var order = new ShopOrder
    {
        StripePaymentIntentId = intent, UserId = 325, Status = status, TotalNok = total,
        OrderType = type, Deleted = deleted,
    };
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return order;
}

async Task<IActionResult> Claim(ShopOrder order, string? intent = null, int? userId = 325)
{
    await using var context = new BannerShopDbContext(options);
    var stripe = new StripePaymentService(Options.Create(new StripeOptions()),
        new SystemSettingsService(context, cache), NullLogger<StripePaymentService>.Instance);
    var orders = new OrderService(context, null!, null!, null!, stripe, null!, null!, null!,
        Options.Create(new TestingOptions()), NullLogger<OrderService>.Instance);
    var controller = new OrdersController(orders)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };
    if (userId.HasValue)
        controller.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString())], "Fixture"));
    return await controller.ClaimMetaPurchase(order.Id,
        new MetaPurchaseRequest { PaymentIntentId = intent ?? order.StripePaymentIntentId! }, default);
}

var authorized = await Order("pi_authorized");
Check(await Claim(authorized, userId: null) is UnauthorizedResult, "Login required.");
Check(await Claim(authorized, userId: 999) is NoContentResult, "Only the order owner can claim.");
Check(await Claim(authorized, intent: "pi_wrong") is NoContentResult, "Must verify the order's linked intent.");
var race = await Task.WhenAll(Claim(authorized), Claim(authorized));
Check(race.OfType<NoContentResult>().Count() == 1, "Concurrent claims only grant one browser the event.");
Check(JsonSerializer.Serialize(race.OfType<OkObjectResult>().Single().Value) == "{\"valueNok\":123.45}",
    "NOK value from Stripe authorization, not the order estimate; no personalization.");
Check(await Claim(authorized) is NoContentResult, "A subsequent context cannot re-claim.");
Check((await db.Orders.AsNoTracking().SingleAsync(o => o.Id == authorized.Id)).Status == OrderStatus.PendingPayment,
    "Tracking doesn't change the payment lifecycle or depend on webhook timing.");

var captured = await Order("pi_captured");
Check(await Claim(captured) is OkObjectResult capture &&
    JsonSerializer.Serialize(capture.Value) == "{\"valueNok\":98.76}", "An already captured intent uses amount received.");

foreach (var order in new[] {
    await Order("pi_declined", status: OrderStatus.Paid),
    await Order("pi_testmode"),
    await Order("pi_eur"),
    await Order("pi_mock_1", status: OrderStatus.Paid),
    await Order("pi_unused", total: 0m),
    await Order("pi_unused", type: OrderType.CreditPack),
    await Order("pi_unused", status: OrderStatus.Cancelled),
    await Order("pi_unused", deleted: true)
})
    Check(await Claim(order) is NoContentResult, "Not a live confirmed banner payment: " + order.Id);

static void Check(bool passed, string label)
{
    if (!passed) throw new InvalidOperationException(label);
    Console.WriteLine("PASS: " + label);
}

sealed class StripeFixture : HttpMessageHandler
{
    private readonly TaskCompletionSource _bothLookups = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _authorizedLookups;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // No real network calls. Hold both authorization responses to exercise the atomic DB update.
        if (request.Method != HttpMethod.Get || request.RequestUri?.Host != "api.stripe.com")
            throw new InvalidOperationException("Unexpected Stripe fixture request.");

        var id = request.RequestUri.Segments[^1];
        var status = id switch
        {
            "pi_declined" => "requires_payment_method",
            "pi_captured" => "succeeded",
            "pi_authorized" or "pi_testmode" or "pi_eur" => "requires_capture",
            _ => throw new InvalidOperationException("Ineligible purchase reached Stripe: " + id),
        };
        if (id == "pi_authorized")
        {
            if (Interlocked.Increment(ref _authorizedLookups) == 2) _bothLookups.SetResult();
            await _bothLookups.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                id, @object = "payment_intent", status, livemode = id != "pi_testmode",
                currency = id == "pi_eur" ? "eur" : "nok",
                amount = 12345, amount_capturable = 12345, amount_received = 9876,
            }),
        };
    }
}
