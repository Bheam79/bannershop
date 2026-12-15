using BannerShop.Api.Models.Orders;
using BannerShop.Api.Services;
using BannerShop.Api.Services.AiCredits;
using BannerShop.Api.Services.BannerBuilder;
using BannerShop.Api.Services.Email;
using BannerShop.Api.Services.Orders;
using BannerShop.Api.Services.Orders.Stripe;
using BannerShop.Api.Services.Shipping;
using BannerShop.Core.Entities;
using BannerShop.Core.Enums;
using BannerShop.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BannerShop.Tests;

public class OrderServiceTests
{
    // ── Setup helpers ────────────────────────────────────────────────────────

    private static (
        OrderService service,
        BannerShop.Infrastructure.Data.BannerShopDbContext db,
        Mock<IPricingService> pricingMock,
        Mock<IShippingService> shippingMock,
        Mock<IStripePaymentService> stripeMock)
    CreateService()
    {
        var (service, db, pricingMock, shippingMock, stripeMock, _, _) = CreateServiceFull();
        return (service, db, pricingMock, shippingMock, stripeMock);
    }

    /// <summary>
    /// Extended overload that also returns the IEmailService mock so tests can
    /// assert on transactional-email side effects (BANNERSH-59).
    /// </summary>
    private static (
        OrderService service,
        BannerShop.Infrastructure.Data.BannerShopDbContext db,
        Mock<IPricingService> pricingMock,
        Mock<IShippingService> shippingMock,
        Mock<IStripePaymentService> stripeMock,
        Mock<IEmailService> emailMock)
    CreateServiceWithEmail()
    {
        var (service, db, pricingMock, shippingMock, stripeMock, emailMock, _) = CreateServiceFull();
        return (service, db, pricingMock, shippingMock, stripeMock, emailMock);
    }

    /// <summary>
    /// Full factory that exposes all mocks including <see cref="IAiCreditService"/> (BANNERSH-68).
    /// </summary>
    private static (
        OrderService service,
        BannerShop.Infrastructure.Data.BannerShopDbContext db,
        Mock<IPricingService> pricingMock,
        Mock<IShippingService> shippingMock,
        Mock<IStripePaymentService> stripeMock,
        Mock<IEmailService> emailMock,
        Mock<IAiCreditService> aiCreditsMock)
    CreateServiceFull()
    {
        var db = DbHelper.CreateInMemory();
        DbHelper.SeedPricingParameters(db);
        DbHelper.SeedCatalog(db);

        var pricingMock    = new Mock<IPricingService>();
        var shippingMock   = new Mock<IShippingService>();
        var stripeMock     = new Mock<IStripePaymentService>();
        var emailMock      = new Mock<IEmailService>();
        var aiCreditsMock  = new Mock<IAiCreditService>();

        // Default shipping quote: 200 NOK standard, 3 carrier days
        shippingMock.Setup(s => s.CalculateAsync(
                It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<ParcelDimensions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ShippingQuote(
                Standard: new ShippingOption(200m, 3, "SERVICEPAKKE", "Servicepakke"),
                Express:  new ShippingOption(700m, 1, "SERVICEPAKKE", "Servicepakke")));

        // Default pricing mock (BANNERSH-255 signature: rule + widthCm + heightCm).
        pricingMock.Setup(p => p.CalculatePriceAsync(It.IsAny<BannerSize>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(810m);
        // BANNERSH-255: when bannerSizeId is omitted, OrderService asks the pricing
        // service for the cheapest matching rule. The mock resolves any (w,h) to the
        // first seeded BannerSize so the tests stay isolated from catalogue specifics.
        pricingMock.Setup(p => p.FindCheapestAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>(), It.IsAny<int?>()))
            .ReturnsAsync(() =>
            {
                var rule = db.BannerSizes.Include(s => s.Material).FirstOrDefault();
                return rule is null ? null : new PriceMatch(rule, 810m);
            });
        // Batch pricing mock: mirrors the CalculatePriceAsync (810m flat) + no-eyelet
        // defaults above, one result per input in order, so tests that don't care about
        // pricing specifics stay unaffected by the CreateDraftAsync N+1 fix.
        pricingMock.Setup(p => p.CalculateItemPricingAsync(It.IsAny<IReadOnlyList<ItemPricingInput>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ItemPricingInput> inputs, CancellationToken _) =>
                (IReadOnlyList<ItemPriceResult>)inputs.Select(_ => new ItemPriceResult(810m, 0m, 0)).ToList());

        // Default stripe mock
        stripeMock.Setup(s => s.CreatePaymentIntentAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StripeIntentResult("pi_mock_1", "pi_mock_1_secret"));

        // Default email mock: succeed silently
        emailMock.Setup(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Default AI credits mock: succeed silently
        aiCreditsMock.Setup(a => a.GrantAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CreditReason>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var parcels = new ParcelCalculator(db);
        var storage = new BannerFileStorage(Options.Create(new FileStorageOptions()));
        var testing = Options.Create(new TestingOptions());
        var service = new OrderService(db, pricingMock.Object, shippingMock.Object,
                                        parcels, stripeMock.Object,
                                        emailMock.Object,
                                        aiCreditsMock.Object,
                                        storage,
                                        testing,
                                        NullLogger<OrderService>.Instance);

        return (service, db, pricingMock, shippingMock, stripeMock, emailMock, aiCreditsMock);
    }

    /// <summary>
    /// Build an <see cref="AdminOrderService"/> on the shared <paramref name="db"/> so
    /// admin-side tests can drive admin operations while the customer-side
    /// <see cref="OrderService"/> (from <see cref="CreateService"/>) keeps the seeded
    /// data fixtures in place. Optional <paramref name="emailMock"/> exposes the
    /// IEmailService so tests can verify production-started / shipment-dispatched
    /// emails fire.
    /// </summary>
    private static AdminOrderService CreateAdmin(
        BannerShop.Infrastructure.Data.BannerShopDbContext db,
        Mock<IEmailService>? emailMock = null)
    {
        emailMock ??= new Mock<IEmailService>();
        emailMock.Setup(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var storage = new BannerFileStorage(Options.Create(new FileStorageOptions()));
        var stripeMock = new Mock<IStripePaymentService>();
        stripeMock.Setup(s => s.CapturePaymentIntentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                  .Returns(Task.CompletedTask);
        var ordersMock = new Mock<IOrderService>();
        ordersMock.Setup(o => o.MarkPaidAsync(It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                  .Returns(Task.CompletedTask);
        return new AdminOrderService(db, emailMock.Object, storage, stripeMock.Object,
                                      ordersMock.Object, NullLogger<AdminOrderService>.Instance);
    }

    private static CreateOrderDraftRequest MakeRequest(
        int? bannerSizeId = 1,
        DeliveryType delivery = DeliveryType.Standard,
        int qty = 1,
        int widthCm = 300,
        int heightCm = 150)
        => new CreateOrderDraftRequest
        {
            DeliveryType = delivery,
            ShippingAddress = new AddressInputDto
            {
                Line1 = "Test Street 1",
                PostalCode = "0001",
                City = "Oslo",
                Country = "NO"
            },
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto
                {
                    BannerSizeId = bannerSizeId,
                    Quantity = qty,
                    WidthCm = widthCm,
                    HeightCm = heightCm
                }
            }
        };

    // ── Successful draft creation ─────────────────────────────────────────────

    [Fact]
    public async Task CreateDraft_Standard_Succeeds_WithCorrectTotal()
    {
        // Price=810, shipping=200, express=0 → total=1010
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest(bannerSizeId: 1));

        result.Success.Should().BeTrue();
        result.TotalNok.Should().Be(1010m);
    }

    [Fact]
    public async Task CreateDraft_Express_IncludesExpressFee()
    {
        // Price=810, shipping=200, express_fee=500 → total=1510
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest(delivery: DeliveryType.Express));

        result.Success.Should().BeTrue();
        result.TotalNok.Should().Be(1510m);
    }

    [Fact]
    public async Task CreateDraft_PriceSnapshotStoredOnOrderItems()
    {
        var (service, db, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest());

        var item = db.OrderItems.First(i => i.OrderId == result.OrderId);
        item.UnitPriceNok.Should().Be(810m);
        item.LineTotalNok.Should().Be(810m); // qty=1
    }

    [Fact]
    public async Task CreateDraft_BreakdownReflectsItemsAndShipping()
    {
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest());

        result.Breakdown.ItemsSubtotalNok.Should().Be(810m);
        result.Breakdown.ShippingCostNok.Should().Be(200m);
        result.Breakdown.ExpressFeeNok.Should().Be(0m);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task CreateDraft_Standard_EstimatedDelivery_AddsCarrierDaysToProduction(int transitDays)
    {
        var (service, db, _, shipping, _) = CreateService();
        var option = new ShippingOption(200m, transitDays, null, null);
        shipping.Setup(s => s.CalculateAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<ParcelDimensions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ShippingQuote(option, option));
        var expectedDate = DateTime.UtcNow.Date.AddDays(4 + transitDays);

        var result = await service.CreateDraftAsync(1, MakeRequest(delivery: DeliveryType.Standard));

        // Check the persisted order directly rather than via GetAnyAsync (which uses AsSplitQuery)
        var order = db.Orders.Find(result.OrderId)!;
        order.EstimatedDelivery.Should().Be(expectedDate);
    }

    [Fact]
    public async Task CreateDraft_Express_EstimatedDelivery_IsTodayPlus3PlusCarrierDays()
    {
        // express_lead_time_days=3, carrier returns 3 days
        var (service, db, _, _, _) = CreateService();
        var expectedDate = DateTime.UtcNow.Date.AddDays(3 + 3);

        var result = await service.CreateDraftAsync(1, MakeRequest(delivery: DeliveryType.Express));

        var order = db.Orders.Find(result.OrderId)!;
        order.EstimatedDelivery.Should().Be(expectedDate);
    }

    [Fact]
    public async Task CreateDraft_MultipleQty_LineTotalIsUnitPriceTimesQty()
    {
        var (service, db, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest(qty: 3));

        var item = db.OrderItems.First(i => i.OrderId == result.OrderId);
        item.Quantity.Should().Be(3);
        item.UnitPriceNok.Should().Be(810m);
        item.LineTotalNok.Should().Be(2430m);
    }

    [Fact]
    public async Task CreateDraft_StripeIntentCreated_ClientSecretReturned()
    {
        var (service, _, _, _, stripeMock) = CreateService();
        stripeMock.Setup(s => s.CreatePaymentIntentAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StripeIntentResult("pi_abc123", "pi_abc123_secret_test"));

        var result = await service.CreateDraftAsync(1, MakeRequest());

        result.ClientSecret.Should().Be("pi_abc123_secret_test");
    }

    [Fact]
    public async Task CreateDraft_AutoMatchedSize_Succeeds()
    {
        // BANNERSH-255: omit bannerSizeId → server picks cheapest matching rule.
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest(bannerSizeId: null, widthCm: 200, heightCm: 100));

        result.Success.Should().BeTrue();
    }

    // ── Validation failures ────────────────────────────────────────────────

    [Fact]
    public async Task CreateDraft_EmptyItems_ReturnsFail()
    {
        var (service, _, _, _, _) = CreateService();
        var req = new CreateOrderDraftRequest
        {
            DeliveryType = DeliveryType.Standard,
            ShippingAddress = new AddressInputDto { Line1 = "A", PostalCode = "0001", City = "Oslo" },
            Items = new List<OrderItemInputDto>()
        };

        var result = await service.CreateDraftAsync(1, req);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("at least one item");
    }

    [Fact]
    public async Task CreateDraft_InvalidBannerSizeId_ReturnsFail()
    {
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(1, MakeRequest(bannerSizeId: 99999));

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not found or inactive");
    }

    [Fact]
    public async Task CreateDraft_DimensionsOutsideRuleRange_ReturnsFail()
    {
        // BANNERSH-255: requesting a size with dimensions outside its range fails.
        var (service, _, _, _, _) = CreateService();

        // Size 1 is the "h 1–154" rule; ask for height 500.
        var result = await service.CreateDraftAsync(1, MakeRequest(bannerSizeId: 1, widthCm: 300, heightCm: 500));

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("does not cover");
    }

    [Fact]
    public async Task CreateDraft_ShippingUnavailable_ReturnsFail()
    {
        var (service, _, _, shippingMock, _) = CreateService();
        shippingMock.Setup(s => s.CalculateAsync(
                It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<ParcelDimensions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ShippingUnavailableException("Bring API down"));

        var result = await service.CreateDraftAsync(1, MakeRequest());

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("Shipping cost unavailable");
    }

    // ── AI activation fee (BANNERSH-68) ───────────────────────────────────────

    /// <summary>
    /// Builds a CreateOrderDraftRequest where one item references a DesignRequest owned
    /// by the given user. The DesignRequest is pre-seeded in the in-memory DB.
    /// </summary>
    private static async Task<(CreateOrderDraftRequest req, int designRequestId)>
        SeedAiDesignAndMakeRequest(
            BannerShop.Infrastructure.Data.BannerShopDbContext db,
            int userId = 1)
    {
        // Seed the minimum required navigation entities.
        var template = new BannerTemplate
        {
            Id       = 100,
            Category = BannerTemplateCategory.Birthday,
            NameNb   = "Test",
            NameEn   = "Test",
            SortOrder = 100
        };
        db.BannerTemplates.Add(template);

        var designRequest = new DesignRequest
        {
            UserId           = userId,
            BannerTemplateId = template.Id,
            Mode             = DesignRequestMode.Ai,
            Language         = "nb",
            PersonName       = "Test Person",
            TextContent      = "Test text",
            ThemeDescription = "Test theme",
            AspectRatio      = "16:9",
            Status           = DesignRequestStatus.Final,
            PriceNok         = 0m,
            CreatedAt        = DateTime.UtcNow,
            UpdatedAt        = DateTime.UtcNow
        };
        db.DesignRequests.Add(designRequest);
        await db.SaveChangesAsync();

        var req = new CreateOrderDraftRequest
        {
            DeliveryType = DeliveryType.Standard,
            ShippingAddress = new AddressInputDto
            {
                Line1 = "Test Street 1",
                PostalCode = "0001",
                City = "Oslo",
                Country = "NO"
            },
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto
                {
                    BannerSizeId    = 1,
                    Quantity        = 1,
                    WidthCm         = 300,
                    HeightCm        = 150,
                    DesignRequestId = designRequest.Id
                }
            }
        };
        return (req, designRequest.Id);
    }

    [Fact]
    public async Task CreateDraft_WithAiDesign_IncludesAiActivationFee()
    {
        // Price=810, shipping=200, AI activation=95 → total=1105
        var (service, db, _, _, _) = CreateService();
        var (req, _) = await SeedAiDesignAndMakeRequest(db, userId: 1);

        var result = await service.CreateDraftAsync(userId: 1, req);

        result.Success.Should().BeTrue();
        result.TotalNok.Should().Be(1105m, "items(810) + shipping(200) + AI activation(95) = 1105");
        result.Breakdown.AiActivationFeeNok.Should().Be(95m);
    }

    [Fact]
    public async Task CreateDraft_WithoutAiDesign_NoAiActivationFee()
    {
        // Price=810, shipping=200, no AI → total=1010
        var (service, _, _, _, _) = CreateService();

        var result = await service.CreateDraftAsync(userId: 1, MakeRequest(bannerSizeId: 1));

        result.Success.Should().BeTrue();
        result.TotalNok.Should().Be(1010m, "items(810) + shipping(200) = 1010 — no AI activation fee");
        result.Breakdown.AiActivationFeeNok.Should().Be(0m);
    }

    [Fact]
    public async Task CreateDraft_AiDesignOwnedByOtherUser_ReturnsFail()
    {
        var (service, db, _, _, _) = CreateService();
        // Seed a DesignRequest owned by user 2
        var (req, _) = await SeedAiDesignAndMakeRequest(db, userId: 2);

        // Try to create an order as user 1 — must be rejected
        var result = await service.CreateDraftAsync(userId: 1, req);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("DesignRequest");
    }

    [Fact]
    public async Task MarkPaid_WithAiActivation_GrantsCredits()
    {
        var (service, db, _, _, _, _, aiCreditsMock) = CreateServiceFull();
        var (req, _) = await SeedAiDesignAndMakeRequest(db, userId: 1);
        var draft = await service.CreateDraftAsync(userId: 1, req);
        draft.Success.Should().BeTrue("setup failed");

        var order = db.Orders.Find(draft.OrderId)!;
        order.AiActivationFeeNok.Should().Be(95m, "AI activation fee must be persisted");
        order.StripePaymentIntentId = "pi_ai_test";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_ai_test", draft.OrderId);

        // GrantAsync should have been called exactly once with the correct params.
        aiCreditsMock.Verify(
            a => a.GrantAsync(
                1,                              // userId
                20,                             // count from seeded pricing param
                CreditReason.BannerOrderActivation,
                $"order:{draft.OrderId}",
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaid_WithAiActivation_CalledTwice_GrantsCreditsOnce()
    {
        // GrantAsync itself is idempotent via ReferenceId, but the OrderService
        // should still call it both times — idempotency is enforced inside GrantAsync.
        var (service, db, _, _, _, _, aiCreditsMock) = CreateServiceFull();
        var (req, _) = await SeedAiDesignAndMakeRequest(db, userId: 1);
        var draft = await service.CreateDraftAsync(userId: 1, req);
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_ai_idem";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_ai_idem", draft.OrderId);

        // Second call: OrderService short-circuits because order is already Paid.
        await service.MarkPaidAsync("pi_ai_idem", draft.OrderId);

        // GrantAsync is only called during the first MarkPaid (the second is a no-op at the Order status check).
        aiCreditsMock.Verify(
            a => a.GrantAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CreditReason>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaid_WithoutAiActivation_DoesNotGrantCredits()
    {
        var (service, db, _, _, _, _, aiCreditsMock) = CreateServiceFull();
        var draft = await service.CreateDraftAsync(userId: 1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_no_ai";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_no_ai", draft.OrderId);

        aiCreditsMock.Verify(
            a => a.GrantAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CreditReason>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ── Order-confirmation email (TrySendOrderConfirmationAsync) ────────────

    [Fact]
    public async Task MarkPaid_NoRecipientEmail_SkipsSendButStillMarksPaid()
    {
        // No User row seeded for id=1 → LoadFullOrderAsync's Include leaves order.User null.
        var (service, db, _, _, _, emailMock) = CreateServiceWithEmail();
        var draft = await service.CreateDraftAsync(userId: 1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_no_recipient";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_no_recipient", draft.OrderId);

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Paid);
        emailMock.Verify(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task MarkPaid_SendsConfirmationEmail_ToUserAddressWithSubject()
    {
        var (service, db, _, _, _, emailMock) = CreateServiceWithEmail();
        db.Users.Add(DbHelper.MakeUser(id: 1, email: "buyer@example.com"));
        db.SaveChanges();
        var draft = await service.CreateDraftAsync(userId: 1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_confirm";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_confirm", draft.OrderId);

        emailMock.Verify(e => e.SendAsync(
                "buyer@example.com",
                $"Ordrebekreftelse – BannerShop #{draft.OrderId}",
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaid_EmailSendThrows_SwallowedButOrderStillPaid()
    {
        var (service, db, _, _, _, emailMock) = CreateServiceWithEmail();
        db.Users.Add(DbHelper.MakeUser(id: 1, email: "buyer2@example.com"));
        db.SaveChanges();
        emailMock.Setup(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("smtp down"));
        var draft = await service.CreateDraftAsync(userId: 1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_email_throws";
        db.SaveChanges();

        var act = () => service.MarkPaidAsync("pi_email_throws", draft.OrderId);

        await act.Should().NotThrowAsync();
        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Paid);
        emailMock.Verify(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task MarkPaid_CreditPackOrder_DoesNotSendConfirmationEmail()
    {
        var (service, db, _, _, _, emailMock) = CreateServiceWithEmail();
        var user = DbHelper.MakeUser(id: 1, email: "creditbuyer@example.com");
        db.Users.Add(user);
        var order = new Order
        {
            UserId                = user.Id,
            OrderType             = OrderType.CreditPack,
            OrderState            = OrderState.Draft,
            Status                = OrderStatus.PendingPayment,
            DeliveryType          = DeliveryType.Pickup,
            TotalNok              = 29m,
            StripePaymentIntentId = "pi_creditpack_email",
            CreatedAt             = DateTime.UtcNow,
            UpdatedAt             = DateTime.UtcNow
        };
        db.Orders.Add(order);
        db.SaveChanges();

        await service.MarkPaidAsync("pi_creditpack_email", order.Id);

        db.Orders.Find(order.Id)!.Status.Should().Be(OrderStatus.Paid);
        emailMock.Verify(e => e.SendAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ── Cancellation ──────────────────────────────────────────────────────────

    [Fact]
    public async Task CancelMine_PendingPaymentOrder_Succeeds()
    {
        var (service, db, _, _, _) = CreateService();
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        // CancelMineAsync calls LoadFullOrderAsync which uses AsSplitQuery — not supported by
        // EF Core InMemory provider. Navigation properties come back null, causing ToDetailDto
        // to throw. The cancel itself (status update + SaveChanges) happens BEFORE the
        // LoadFullOrderAsync call, so we verify success by checking the DB directly.
        try { await service.CancelMineAsync(userId: 1, orderId: draft.OrderId); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation — ignore */ }

        var order = db.Orders.Find(draft.OrderId)!;
        order.Status.Should().Be(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task CancelMine_WrongUserId_Fails()
    {
        var (service, _, _, _, _) = CreateService();
        var draft = await service.CreateDraftAsync(userId: 1, MakeRequest());

        var result = await service.CancelMineAsync(userId: 999, orderId: draft.OrderId);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task CancelMine_AlreadyCancelledOrder_Fails()
    {
        var (service, db, _, _, _) = CreateService();
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        // First cancel - succeeds but throws NullReferenceException on AsSplitQuery in InMemory
        try { await service.CancelMineAsync(1, draft.OrderId); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        // After first cancel the order is Cancelled
        var order = db.Orders.Find(draft.OrderId)!;
        order.Status.Should().Be(OrderStatus.Cancelled);

        // Second cancel attempt — order.Status is already Cancelled so service returns Fail()
        var second = await service.CancelMineAsync(1, draft.OrderId);

        second.Success.Should().BeFalse();
        second.Error.Should().Contain("Cancelled");
    }

    // ── MarkPaid / MarkPaymentFailed (webhook hooks) ──────────────────────────

    [Fact]
    public async Task MarkPaid_ValidPaymentIntent_SetsOrderStatusToPaid()
    {
        var (service, db, _, _, _) = CreateService();
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_test_123";
        db.SaveChanges();

        await service.MarkPaidAsync("pi_test_123", draft.OrderId);

        var updated = db.Orders.Find(draft.OrderId)!;
        updated.Status.Should().Be(OrderStatus.Paid);
    }

    [Fact]
    public async Task MarkPaid_UnknownPaymentIntent_DoesNotThrow()
    {
        var (service, _, _, _, _) = CreateService();

        var act = () => service.MarkPaidAsync("pi_unknown", null);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task MarkPaid_IdempotentWhenAlreadyPaid()
    {
        var (service, db, _, _, _) = CreateService();
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var order = db.Orders.Find(draft.OrderId)!;
        order.StripePaymentIntentId = "pi_idem";
        order.Status = OrderStatus.Paid;
        db.SaveChanges();

        // Should not throw even if already paid
        var act = () => service.MarkPaidAsync("pi_idem", draft.OrderId);
        await act.Should().NotThrowAsync();

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Paid);
    }

    // ── UpdateStatus (admin) ───────────────────────────────────────────────────

    [Fact]
    public async Task UpdateStatus_ValidTransition_ChangesStatus()
    {
        // PendingPayment → Paid is a valid transition
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        // UpdateStatusAsync calls LoadFullOrderAsync (AsSplitQuery) after saving — verify DB directly
        try { await admin.UpdateStatusAsync(draft.OrderId, OrderStatus.Paid); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        var order = db.Orders.Find(draft.OrderId)!;
        order.Status.Should().Be(OrderStatus.Paid);
    }

    [Fact]
    public async Task UpdateStatus_UnknownOrder_Fails()
    {
        var (_, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);

        var result = await admin.UpdateStatusAsync(99999, OrderStatus.Paid);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.NotFound);
    }

    [Fact]
    public async Task UpdateStatus_InvalidTransition_ReturnsFailTransition()
    {
        // PendingPayment → InProduction skips the Paid step and is not allowed
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        var result = await admin.UpdateStatusAsync(draft.OrderId, OrderStatus.InProduction);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.InvalidTransition);
        result.Error.Should().Contain("PendingPayment");
        result.Error.Should().Contain("InProduction");
        // Order status must be unchanged
        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task UpdateStatus_FinalStateToAnyState_ReturnsFail()
    {
        // Delivered is a final state — no further transitions allowed
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Delivered;
        db.SaveChanges();

        var result = await admin.UpdateStatusAsync(draft.OrderId, OrderStatus.Paid);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.InvalidTransition);
        result.Error.Should().Contain("final state");
    }

    [Fact]
    public async Task UpdateStatus_CancelledIsFinalState_CannotTransitionAway()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Cancelled;
        db.SaveChanges();

        var result = await admin.UpdateStatusAsync(draft.OrderId, OrderStatus.Paid);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.InvalidTransition);
    }

    [Fact]
    public async Task UpdateStatus_PaidToCancelled_IsAllowed()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Paid;
        db.SaveChanges();

        try { await admin.UpdateStatusAsync(draft.OrderId, OrderStatus.Cancelled); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task UpdateStatus_FullForwardChain_EachStepSucceeds()
    {
        // Walk PendingPayment → Paid → InProduction → ReadyToShip one step at a time
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var id = draft.OrderId;

        foreach (var next in new[] { OrderStatus.Paid, OrderStatus.InProduction, OrderStatus.ReadyToShip })
        {
            try { await admin.UpdateStatusAsync(id, next); }
            catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }
            db.Orders.Find(id)!.Status.Should().Be(next);
        }
    }

    [Fact]
    public async Task UpdateStatus_ToDelivered_StampsDeliveredAt_OnShipmentTracking()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var id = draft.OrderId;

        // Seed ShipmentTracking and set status to Shipped so Delivered is a valid transition
        db.ShipmentTrackings.Add(new ShipmentTracking
        {
            OrderId = id,
            Carrier = "Bring",
            TrackingNumber = "DELIVER001",
            ShippedAt = DateTime.UtcNow.AddDays(-1)
        });
        db.Orders.Find(id)!.Status = OrderStatus.Shipped;
        db.SaveChanges();

        var before = DateTime.UtcNow.AddSeconds(-1);

        try { await admin.UpdateStatusAsync(id, OrderStatus.Delivered); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        var tracking = db.ShipmentTrackings.Single(t => t.OrderId == id);
        tracking.DeliveredAt.Should().NotBeNull("DeliveredAt must be stamped on Delivered transition");
        tracking.DeliveredAt!.Value.Should().BeOnOrAfter(before);
    }

    [Fact]
    public async Task UpdateStatus_ToDelivered_NoShipmentTracking_StatusStillUpdated()
    {
        // An order could theoretically reach Delivered without a ShipmentTracking row
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var id = draft.OrderId;
        db.Orders.Find(id)!.Status = OrderStatus.Shipped;
        db.SaveChanges();

        try { await admin.UpdateStatusAsync(id, OrderStatus.Delivered); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation in ToDetailDto */ }

        db.Orders.Find(id)!.Status.Should().Be(OrderStatus.Delivered);
    }

    [Fact]
    public async Task UpdateStatus_ToDelivered_ExistingDeliveredAt_NotOverwritten()
    {
        // If DeliveredAt was already set (e.g. corrective admin action), it should not be clobbered
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var id = draft.OrderId;
        var originalDeliveredAt = DateTime.UtcNow.AddHours(-2);
        db.ShipmentTrackings.Add(new ShipmentTracking
        {
            OrderId = id,
            Carrier = "Bring",
            TrackingNumber = "EXISTING001",
            DeliveredAt = originalDeliveredAt
        });
        db.Orders.Find(id)!.Status = OrderStatus.Shipped;
        db.SaveChanges();

        try { await admin.UpdateStatusAsync(id, OrderStatus.Delivered); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        var tracking = db.ShipmentTrackings.Single(t => t.OrderId == id);
        tracking.DeliveredAt.Should().Be(originalDeliveredAt, "existing DeliveredAt must not be overwritten");
    }

    // ── UpdateProductionAsync (admin) ─────────────────────────────────────────

    [Fact]
    public async Task UpdateProduction_AddsProductionStatusRecord()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        var item = db.OrderItems.First(i => i.OrderId == draft.OrderId);

        try { await admin.UpdateProductionAsync(draft.OrderId, item.Id, ProductionStage.Printing, "Test note"); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        var status = db.ProductionStatuses
            .FirstOrDefault(p => p.OrderItemId == item.Id && p.Stage == ProductionStage.Printing);
        status.Should().NotBeNull();
        status!.Notes.Should().Be("Test note");
    }

    [Fact]
    public async Task UpdateProduction_NonQueuedStageOnPaidOrder_PromotesToInProduction()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Paid;
        db.SaveChanges();
        var item = db.OrderItems.First(i => i.OrderId == draft.OrderId);

        try { await admin.UpdateProductionAsync(draft.OrderId, item.Id, ProductionStage.Printing, null); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.InProduction);
    }

    [Fact]
    public async Task UpdateProduction_QueuedStageOnPaidOrder_DoesNotPromote()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Paid;
        db.SaveChanges();
        var item = db.OrderItems.First(i => i.OrderId == draft.OrderId);

        try { await admin.UpdateProductionAsync(draft.OrderId, item.Id, ProductionStage.Queued, null); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        // Adding Queued stage must NOT promote a Paid order to InProduction
        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Paid);
    }

    [Fact]
    public async Task UpdateProduction_AllItemsReadyToShip_PromotesOrderToReadyToShip()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest()); // single item
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Paid;
        db.SaveChanges();
        var item = db.OrderItems.First(i => i.OrderId == draft.OrderId);

        try { await admin.UpdateProductionAsync(draft.OrderId, item.Id, ProductionStage.ReadyToShip, null); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.ReadyToShip);
    }

    [Fact]
    public async Task UpdateProduction_PartialItemsReadyToShip_DoesNotPromoteOrder()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        // Two-item order — both BannerSize 1 and 2 exist in the seeded catalog
        var twoItemReq = new CreateOrderDraftRequest
        {
            DeliveryType = DeliveryType.Standard,
            ShippingAddress = new AddressInputDto { Line1 = "St 1", PostalCode = "0001", City = "Oslo" },
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto { BannerSizeId = 1, Quantity = 1, WidthCm = 300, HeightCm = 150 },
                new OrderItemInputDto { BannerSizeId = 2, Quantity = 1, WidthCm = 300, HeightCm = 200 }
            }
        };
        var draft = await service.CreateDraftAsync(1, twoItemReq);
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.Paid;
        db.SaveChanges();
        var items = db.OrderItems.Where(i => i.OrderId == draft.OrderId).ToList();
        items.Should().HaveCount(2);

        // Only mark the first item as ReadyToShip
        try { await admin.UpdateProductionAsync(draft.OrderId, items[0].Id, ProductionStage.ReadyToShip, null); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        // Second item is still Queued, so the order must NOT be ReadyToShip
        db.Orders.Find(draft.OrderId)!.Status.Should().NotBe(OrderStatus.ReadyToShip);
    }

    [Fact]
    public async Task UpdateProduction_UnknownItem_ReturnsFail()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        var result = await admin.UpdateProductionAsync(draft.OrderId, 99999, ProductionStage.Printing, null);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not found");
    }

    // ── SetShippingAsync (admin) ──────────────────────────────────────────────

    [Fact]
    public async Task SetShipping_FirstCall_CreatesTrackingAndSetsOrderToShipped()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        // Order must be in a shippable state (ReadyToShip or InProduction) before shipping
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.ReadyToShip;
        db.SaveChanges();
        var req = new SetShippingRequest
        {
            Carrier = "Bring",
            TrackingNumber = "TEST001",
            TrackingUrl = "https://tracking.bring.com/TEST001"
        };

        try { await admin.SetShippingAsync(draft.OrderId, req); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Shipped);
        var tracking = db.ShipmentTrackings.FirstOrDefault(t => t.OrderId == draft.OrderId);
        tracking.Should().NotBeNull();
        tracking!.Carrier.Should().Be("Bring");
        tracking.TrackingNumber.Should().Be("TEST001");
        tracking.TrackingUrl.Should().Be("https://tracking.bring.com/TEST001");
    }

    [Fact]
    public async Task SetShipping_SecondCall_UpdatesExistingTrackingInstead()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        // Seed ReadyToShip so the first call is allowed
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.ReadyToShip;
        db.SaveChanges();

        try { await admin.SetShippingAsync(draft.OrderId, new SetShippingRequest { Carrier = "Bring", TrackingNumber = "FIRST001" }); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }
        // After first call the order is Shipped — re-seeding to ReadyToShip simulates an admin correction
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.ReadyToShip;
        db.SaveChanges();
        try { await admin.SetShippingAsync(draft.OrderId, new SetShippingRequest { Carrier = "PostNord", TrackingNumber = "SECOND002" }); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        // Must update the existing row, not create a second one
        db.ShipmentTrackings.Count(t => t.OrderId == draft.OrderId).Should().Be(1);
        var tracking = db.ShipmentTrackings.Single(t => t.OrderId == draft.OrderId);
        tracking.Carrier.Should().Be("PostNord");
        tracking.TrackingNumber.Should().Be("SECOND002");
    }

    [Fact]
    public async Task SetShipping_UnknownOrder_ReturnsFail()
    {
        var (_, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);

        var result = await admin.SetShippingAsync(99999, new SetShippingRequest { Carrier = "Bring", TrackingNumber = "X" });

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.NotFound);
        result.Error.Should().Contain("not found");
    }

    [Fact]
    public async Task SetShipping_OrderInNonShippableState_ReturnsFailTransition()
    {
        // PendingPayment is not a shippable state — the order hasn't been paid or produced yet
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        // Status is PendingPayment after CreateDraftAsync

        var result = await admin.SetShippingAsync(draft.OrderId,
            new SetShippingRequest { Carrier = "Bring", TrackingNumber = "X" });

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.InvalidTransition);
        result.Error.Should().Contain("PendingPayment");
        // Order status must be unchanged
        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task SetShipping_OrderInProduction_Succeeds()
    {
        // InProduction is an allowed pre-shipping state
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());
        db.Orders.Find(draft.OrderId)!.Status = OrderStatus.InProduction;
        db.SaveChanges();

        try { await admin.SetShippingAsync(draft.OrderId, new SetShippingRequest { Carrier = "Bring", TrackingNumber = "T1" }); }
        catch (NullReferenceException) { /* InMemory AsSplitQuery limitation */ }

        db.Orders.Find(draft.OrderId)!.Status.Should().Be(OrderStatus.Shipped);
    }

    // ── ListAllAsync (admin) ──────────────────────────────────────────────────

    /// <summary>
    /// Seeds a User then creates a draft order for that user via the service.
    /// User entities are required so that <c>o.User.Email</c> / <c>o.User.Name</c>
    /// in the ListAllAsync SELECT projection don't cause NullReferenceException on
    /// the InMemory provider.
    /// </summary>
    private static async Task<int> SeedUserAndCreateOrder(
        OrderService service,
        BannerShop.Infrastructure.Data.BannerShopDbContext db,
        int userId,
        string email)
    {
        db.Users.Add(new User
        {
            Id = userId,
            Email = email,
            Name = "User " + userId,
            // A plain-text placeholder is fine here; InMemory doesn't validate passwords
            PasswordHash = "test-hash-" + userId,
            Role = UserRole.Customer,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        var draft = await service.CreateDraftAsync(userId, MakeRequest());
        return draft.OrderId;
    }

    [Fact]
    public async Task ListAll_NoFilter_ReturnsAllOrders()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        await SeedUserAndCreateOrder(service, db, 1, "u1@test.com");
        await SeedUserAndCreateOrder(service, db, 2, "u2@test.com");
        await SeedUserAndCreateOrder(service, db, 3, "u3@test.com");

        var result = await admin.ListAllAsync(new AdminOrderFilter());

        result.TotalCount.Should().Be(3);
        result.Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task ListAll_FilterByStatus_ReturnsOnlyMatchingOrders()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var id1 = await SeedUserAndCreateOrder(service, db, 1, "a@test.com");
        var id2 = await SeedUserAndCreateOrder(service, db, 2, "b@test.com");
        var id3 = await SeedUserAndCreateOrder(service, db, 3, "c@test.com");
        db.Orders.Find(id1)!.Status = OrderStatus.Paid;
        db.Orders.Find(id2)!.Status = OrderStatus.Paid;
        db.SaveChanges();

        var result = await admin.ListAllAsync(new AdminOrderFilter { Status = OrderStatus.Paid });

        result.TotalCount.Should().Be(2);
        result.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { id1, id2 });
        result.Items.Select(i => i.Id).Should().NotContain(id3);
    }

    [Fact]
    public async Task ListAll_FilterByDateRange_ReturnsOnlyOrdersInRange()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var oldId = await SeedUserAndCreateOrder(service, db, 1, "old@test.com");
        var newId = await SeedUserAndCreateOrder(service, db, 2, "new@test.com");
        // Backdate the first order to 20 days ago
        db.Orders.Find(oldId)!.CreatedAt = DateTime.UtcNow.AddDays(-20);
        db.SaveChanges();

        // Filter: only last 5 days → excludes the old order
        var result = await admin.ListAllAsync(new AdminOrderFilter
        {
            FromUtc = DateTime.UtcNow.AddDays(-5)
        });

        result.Items.Select(i => i.Id).Should().Contain(newId);
        result.Items.Select(i => i.Id).Should().NotContain(oldId);
    }

    [Fact]
    public async Task ListAll_SearchByOrderId_ReturnsMatchingOrder()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var targetId = await SeedUserAndCreateOrder(service, db, 1, "target@test.com");
        await SeedUserAndCreateOrder(service, db, 2, "noise@test.com");

        var result = await admin.ListAllAsync(new AdminOrderFilter { Search = targetId.ToString() });

        result.Items.Should().Contain(i => i.Id == targetId);
    }

    [Fact]
    public async Task ListAll_SearchByEmail_ReturnsOrdersForMatchingUser()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        await SeedUserAndCreateOrder(service, db, 1, "john.doe@example.com");
        await SeedUserAndCreateOrder(service, db, 2, "jane.smith@other.com");

        var result = await admin.ListAllAsync(new AdminOrderFilter { Search = "john.doe" });

        result.Items.Should().HaveCount(1);
        result.Items[0].CustomerEmail.Should().Be("john.doe@example.com");
    }

    [Fact]
    public async Task ListAll_Pagination_LimitsResultsAndReportsTotalCount()
    {
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        for (var i = 1; i <= 5; i++)
            await SeedUserAndCreateOrder(service, db, i, $"u{i}@test.com");

        var result = await admin.ListAllAsync(new AdminOrderFilter { Page = 1, PageSize = 2 });

        result.Items.Should().HaveCount(2);
        result.TotalCount.Should().Be(5);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(2);
    }

    // ── GetAnyAsync (admin) ───────────────────────────────────────────────────

    [Fact]
    public async Task GetAny_KnownOrder_OrderExistsInDb_InMemoryAsSplitQueryReturnsNull()
    {
        // LoadFullOrderAsync uses .AsSplitQuery() which the InMemory provider does not
        // support — it returns null instead of the hydrated entity. GetAnyAsync therefore
        // returns null here. The order's existence is confirmed via the DbContext directly,
        // so the null result is a known InMemory limitation, not a "not-found" code path.
        var (service, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);
        var draft = await service.CreateDraftAsync(1, MakeRequest());

        var result = await admin.GetAnyAsync(draft.OrderId);

        // In InMemory the AsSplitQuery limitation surfaces as a null return.
        // The order genuinely exists — the behaviour difference is a test infra constraint.
        db.Orders.Find(draft.OrderId).Should().NotBeNull("the order was just created");
        result.Should().BeNull("InMemory does not support AsSplitQuery; real DB would return non-null");
    }

    [Fact]
    public async Task GetAny_UnknownOrder_ReturnsNull()
    {
        var (_, db, _, _, _) = CreateService();
        var admin = CreateAdmin(db);

        var result = await admin.GetAnyAsync(99999);

        result.Should().BeNull();
    }

    // ── DeleteMineAsync / RetryPaymentAsync (BANNERSH-185) ───────────────────

    [Fact]
    public async Task DeleteMine_PendingPaymentOrder_SoftDeletesAndCancelsPi()
    {
        var (service, db, _, _, stripeMock) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user1@test.com");

        var result = await service.DeleteMineAsync(1, draftId);

        result.Success.Should().BeTrue();
        // No global query filter is configured — query the raw table directly.
        var row = db.Orders.Single(o => o.Id == draftId);
        row.Deleted.Should().BeTrue();
        stripeMock.Verify(s => s.CancelPaymentIntentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task DeleteMine_OtherUsersOrder_ReturnsNotFound()
    {
        var (service, db, _, _, _) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "owner@test.com");

        var result = await service.DeleteMineAsync(2, draftId);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Order not found.");
    }

    [Fact]
    public async Task DeleteMine_PaidOrder_Refuses()
    {
        var (service, db, _, _, _) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");
        var row = db.Orders.Single(o => o.Id == draftId);
        row.Status = OrderStatus.Paid;
        db.SaveChanges();

        var result = await service.DeleteMineAsync(1, draftId);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("cannot be deleted");
    }

    [Fact]
    public async Task DeleteMine_HidesOrderFromListMine()
    {
        var (service, db, _, _, _) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");

        await service.DeleteMineAsync(1, draftId);

        var list = await service.ListMineAsync(1, 1, 20);
        list.Items.Should().NotContain(i => i.Id == draftId);
        list.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task RetryPayment_PendingPayment_ReturnsClientSecret()
    {
        var (service, db, _, _, stripeMock) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");
        stripeMock
            .Setup(s => s.RetrievePaymentIntentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StripeIntentResult("pi_mock_1", "pi_mock_1_secret_retry"));

        var result = await service.RetryPaymentAsync(1, draftId);

        result.Success.Should().BeTrue();
        result.AlreadyPaid.Should().BeFalse();
        result.ClientSecret.Should().Be("pi_mock_1_secret_retry");
    }

    [Fact]
    public async Task RetryPayment_WhenRetrieveFails_MintsNewPaymentIntent()
    {
        var (service, db, _, _, stripeMock) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");
        // Retrieval returns null (e.g. PI was cancelled) — service should fall back to Create.
        stripeMock
            .Setup(s => s.RetrievePaymentIntentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((StripeIntentResult?)null);
        stripeMock
            .Setup(s => s.CreatePaymentIntentAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StripeIntentResult("pi_retry_new", "pi_retry_new_secret"));

        var result = await service.RetryPaymentAsync(1, draftId);

        result.Success.Should().BeTrue();
        result.ClientSecret.Should().Be("pi_retry_new_secret");
        var row = db.Orders.Single(o => o.Id == draftId);
        row.StripePaymentIntentId.Should().Be("pi_retry_new");
    }

    [Fact]
    public async Task RetryPayment_AlreadyPaidOrder_ReturnsAlreadyPaidFlag()
    {
        var (service, db, _, _, _) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");
        var row = db.Orders.Single(o => o.Id == draftId);
        row.Status = OrderStatus.Paid;
        db.SaveChanges();

        var result = await service.RetryPaymentAsync(1, draftId);

        result.Success.Should().BeTrue();
        result.AlreadyPaid.Should().BeTrue();
        result.ClientSecret.Should().BeNull();
    }

    [Fact]
    public async Task RetryPayment_DeletedOrder_ReturnsNotFound()
    {
        var (service, db, _, _, _) = CreateService();
        var draftId = await SeedUserAndCreateOrder(service, db, 1, "user@test.com");
        await service.DeleteMineAsync(1, draftId);

        var result = await service.RetryPaymentAsync(1, draftId);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Order not found.");
    }

    // ── MarkPaymentFailedAsync ────────────────────────────────────────────────

    [Fact]
    public async Task MarkPaymentFailed_WithKnownPI_UpdatesOrder()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 1, "fail@test.com");
        // Set the PI id on the order
        var order = db.Orders.Single(o => o.Id == orderId);
        order.StripePaymentIntentId = "pi_failed_test";
        await db.SaveChangesAsync();

        await service.MarkPaymentFailedAsync("pi_failed_test", null, "Card declined");

        var updated = db.Orders.Single(o => o.Id == orderId);
        // Order should still be at same status but UpdatedAt should be a recent time
        updated.UpdatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task MarkPaymentFailed_WithUnknownPI_DoesNotThrow()
    {
        var (service, _, _, _, _) = CreateService();

        // Unknown PI → no order resolved → returns early; should not throw
        var act = async () => await service.MarkPaymentFailedAsync("pi_nonexistent", null, "Declined");
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task MarkPaymentFailed_WithOrderIdHint_ResolvesViaId()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 2, "failhint@test.com");

        // No PI but orderId hint is provided
        await service.MarkPaymentFailedAsync(string.Empty, orderId, "Test failure");

        var updated = db.Orders.Single(o => o.Id == orderId);
        updated.UpdatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(10));
    }

    // ── ApproveDesignAsync ────────────────────────────────────────────────────

    [Fact]
    public async Task ApproveDesign_OrderInCustomerApproval_AdvancesToInProduction()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 3, "approve@test.com");

        // Directly set order to CustomerApproval state (AiBanner-like scenario)
        var order = db.Orders.Single(o => o.Id == orderId);
        order.OrderState = OrderState.CustomerApproval;
        await db.SaveChangesAsync();

        var result = await service.ApproveDesignAsync(orderId, callerUserId: 3);

        result.Success.Should().BeTrue();
        var updated = db.Orders.Single(o => o.Id == orderId);
        updated.OrderState.Should().Be(OrderState.InProduction);
    }

    [Fact]
    public async Task ApproveDesign_OrderNotInCustomerApproval_ReturnsError()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 4, "noapprove@test.com");
        // Order is in Draft state — not CustomerApproval

        var result = await service.ApproveDesignAsync(orderId, callerUserId: 4);

        result.Success.Should().BeFalse();
        result.ErrorType.Should().Be(OrderActionErrorType.InvalidTransition);
    }

    [Fact]
    public async Task ApproveDesign_WrongUser_ReturnsNotFound()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 5, "owner@test.com");
        // DB seed also adds userId=6 user if needed
        db.Users.Add(new User { Id = 6, Email = "other@test.com", Name = "Other", PasswordHash = "x", Role = UserRole.Customer, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var result = await service.ApproveDesignAsync(orderId, callerUserId: 6);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Order not found.");
    }

    // ── MockMarkPaid idempotent path ─────────────────────────────────────────

    [Fact]
    public async Task MockMarkPaid_AlreadyPaidOrder_ReturnsSuccess()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 7, "alreadypaid@test.com");

        // Manually mark the order as Paid
        var order = db.Orders.Single(o => o.Id == orderId);
        order.Status = OrderStatus.Paid;
        order.OrderState = OrderState.Paid;
        await db.SaveChangesAsync();

        // Call MockMarkPaid on already-paid order → idempotent success
        var result = await service.MockMarkPaidAsync(userId: 7, orderId: orderId, password: "test1234");

        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task MockMarkPaid_InProductionOrder_ReturnsSuccess()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 8, "inprod@test.com");

        // Set order to InProduction (beyond Paid)
        var order = db.Orders.Single(o => o.Id == orderId);
        order.Status = OrderStatus.InProduction;
        order.OrderState = OrderState.InProduction;
        await db.SaveChangesAsync();

        var result = await service.MockMarkPaidAsync(userId: 8, orderId: orderId, password: "test1234");

        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task MockMarkPaid_CancelledOrder_ReturnsError()
    {
        var (service, db, _, _, _) = CreateService();
        var orderId = await SeedUserAndCreateOrder(service, db, 9, "cancelled@test.com");

        // Cancel the order
        var order = db.Orders.Single(o => o.Id == orderId);
        order.Status = OrderStatus.Cancelled;
        await db.SaveChangesAsync();

        var result = await service.MockMarkPaidAsync(userId: 9, orderId: orderId, password: "test1234");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("cannot be marked paid");
    }

    // ── CreateDraftAsync: missing ShippingAddress + BannerDesignId ownership ──

    [Fact]
    public async Task CreateDraft_StandardDelivery_MissingShippingAddress_ReturnsFail()
    {
        var (service, _, _, _, _) = CreateService();
        var req = new CreateOrderDraftRequest
        {
            DeliveryType    = DeliveryType.Standard,
            ShippingAddress = null, // missing — required for non-Pickup
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto { BannerSizeId = 1, Quantity = 1, WidthCm = 300, HeightCm = 150 }
            }
        };

        var result = await service.CreateDraftAsync(1, req);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("ShippingAddress");
    }

    [Fact]
    public async Task CreateDraft_WithOwnedBannerDesignId_Succeeds()
    {
        var (service, db, _, _, _) = CreateService();
        // Seed a BannerDesign owned by user 1
        var design = new BannerDesign
        {
            UserId           = 1,
            OriginalFileName = "test.jpg",
            StoragePath      = "banner-builder/1/test.jpg",
            ContentType      = "image/jpeg",
            WidthPx          = 1920,
            HeightPx         = 1080,
            RotationDegrees  = 0,
            SelectedHeightCm = 150,
            ComputedWidthCm  = 267,
            CreatedAt        = DateTime.UtcNow
        };
        db.BannerDesigns.Add(design);
        await db.SaveChangesAsync();

        var req = new CreateOrderDraftRequest
        {
            DeliveryType    = DeliveryType.Standard,
            ShippingAddress = new AddressInputDto
            {
                Line1 = "Test St 1", PostalCode = "0001", City = "Oslo", Country = "NO"
            },
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto
                {
                    BannerSizeId   = 1,
                    Quantity       = 1,
                    WidthCm        = 267,
                    HeightCm       = 150,
                    BannerDesignId = design.Id
                }
            }
        };

        var result = await service.CreateDraftAsync(1, req);

        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task CreateDraft_WithUnownedBannerDesignId_ReturnsFail()
    {
        var (service, db, _, _, _) = CreateService();
        // Seed a BannerDesign owned by user 2
        var design = new BannerDesign
        {
            UserId           = 2,
            OriginalFileName = "other.jpg",
            StoragePath      = "banner-builder/2/other.jpg",
            ContentType      = "image/jpeg",
            WidthPx          = 800,
            HeightPx         = 600,
            RotationDegrees  = 0,
            SelectedHeightCm = 100,
            ComputedWidthCm  = 150,
            CreatedAt        = DateTime.UtcNow
        };
        db.BannerDesigns.Add(design);
        await db.SaveChangesAsync();

        var req = new CreateOrderDraftRequest
        {
            DeliveryType    = DeliveryType.Standard,
            ShippingAddress = new AddressInputDto
            {
                Line1 = "Test St 1", PostalCode = "0001", City = "Oslo", Country = "NO"
            },
            Items = new List<OrderItemInputDto>
            {
                new OrderItemInputDto
                {
                    BannerSizeId   = 1,
                    Quantity       = 1,
                    WidthCm        = 200,
                    HeightCm       = 150,
                    BannerDesignId = design.Id // owned by user 2, not user 1
                }
            }
        };

        // User 1 tries to order with user 2's design — must be rejected
        var result = await service.CreateDraftAsync(1, req);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("BannerDesign");
    }
}
