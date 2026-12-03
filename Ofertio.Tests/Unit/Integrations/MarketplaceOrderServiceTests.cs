using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Ofertio.Business.Integrations.Auth;
using Ofertio.Business.Integrations.Orders;
using Ofertio.Business.Integrations.Shopee;
using Ofertio.Business.Integrations.TikTokShop;
using Ofertio.Business.Interfaces.Repositories;
using Ofertio.Core.Entities;
using Ofertio.Core.Enums;
using Ofertio.Infrastructure.Services.Integrations.Auth;
using Ofertio.Infrastructure.Services.Integrations.Orders;
using Ofertio.Tests.Helpers;

namespace Ofertio.Tests.Unit.Integrations;

public class MarketplaceOrderServiceTests
{
    private readonly Mock<IMarketplaceOrderRepository> _orderRepository = new();
    private readonly Mock<IMarketplaceStockService> _stockService = new();
    private readonly Mock<IMarketplaceAuthService> _authService = new();
    private readonly Mock<IShopeeIntegrationClient> _shopeeClient = new();
    private readonly Mock<ITikTokShopIntegrationClient> _tikTokClient = new();

    private MarketplaceOrderService CreateService() =>
        new(
            _orderRepository.Object,
            _stockService.Object,
            _authService.Object,
            new MarketplaceSignatureService(),
            _shopeeClient.Object,
            _tikTokClient.Object,
            MarketplaceTestOptionsFactory.ShopeeOptions(),
            MarketplaceTestOptionsFactory.TikTokOptions(),
            NullLogger<MarketplaceOrderService>.Instance);

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldAcknowledge_WhenShopeePayloadIsCorrupted()
    {
        var service = CreateService();

        var result = await service.ProcessWebhookOrderAsync("{invalid", MarketplaceType.Shopee);

        // Confirmado (2xx) para a Shopee não reenviar nem desligar o push.
        Assert.True(result.Status);
        Assert.True(result.AlreadyProcessed);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldAcknowledge_WhenShopeePayloadMissingOrderSn()
    {
        var service = CreateService();
        const string json = """{"code":3,"shop_id":10,"data":{"status":"READY_TO_SHIP"}}""";

        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.Shopee);

        Assert.True(result.Status);
        Assert.Contains("order_sn", result.Descricao, StringComparison.OrdinalIgnoreCase);
        _shopeeClient.Verify(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldReturnIdempotent_WhenOrderAlreadyDeducted()
    {
        var service = CreateService();
        const string json = """{"code":3,"shop_id":10,"data":{"ordersn":"ORD-EXIST","status":"READY_TO_SHIP"}}""";

        _orderRepository
            .Setup(r => r.GetByExternalIdAsync("ORD-EXIST", "10", MarketplaceType.Shopee))
            .ReturnsAsync(new MarketplaceOrder
            {
                ExternalOrderId = "ORD-EXIST",
                ShopId = "10",
                MarketplaceType = MarketplaceType.Shopee,
                Status = "READY_TO_SHIP",
                StockDeducted = true
            });

        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.Shopee);

        Assert.True(result.Status);
        Assert.True(result.AlreadyProcessed);
        _shopeeClient.Verify(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _orderRepository.Verify(r => r.UpdateAsync(It.IsAny<MarketplaceOrder>()), Times.Never);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldDeduct_WhenKnownUnpaidOrderBecomesReadyToShip()
    {
        var service = CreateService();
        const string json = """{"code":3,"shop_id":10,"data":{"ordersn":"ORD-1","status":"READY_TO_SHIP"}}""";
        var existing = new MarketplaceOrder
        {
            ExternalOrderId = "ORD-1",
            ShopId = "10",
            MarketplaceType = MarketplaceType.Shopee,
            Status = "UNPAID",
            StockDeducted = false,
            Lines = [new MarketplaceOrderLine { SkuCode = "SKU-1", ExternalProductId = "1", Quantity = 3 }]
        };
        _orderRepository
            .Setup(r => r.GetByExternalIdAsync("ORD-1", "10", MarketplaceType.Shopee))
            .ReturnsAsync(existing);
        _stockService
            .Setup(s => s.DeductLocalStockAsync("10", "SKU-1", 3, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);

        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.Shopee);

        Assert.True(result.Status);
        Assert.Equal(1, result.LinesProcessed);
        Assert.True(existing.StockDeducted);
        Assert.Equal("READY_TO_SHIP", existing.Status);
        _stockService.Verify(s => s.UpdatePlatformStockAsync("10", "SKU-1", 5, MarketplaceType.Shopee, It.IsAny<CancellationToken>()), Times.Once);
        _orderRepository.Verify(r => r.UpdateAsync(existing), Times.Once);
    }

    [Theory]
    [InlineData("CANCELLED")]
    [InlineData("IN_CANCEL")]
    [InlineData("TO_RETURN")]
    public async Task ProcessWebhookOrderAsync_ShouldRestoreStock_WhenDeductedOrderIsCancelled(string status)
    {
        var service = CreateService();
        var json = "{\"code\":3,\"shop_id\":10,\"data\":{\"ordersn\":\"ORD-C\",\"status\":\"" + status + "\"}}";
        var existing = new MarketplaceOrder
        {
            ExternalOrderId = "ORD-C",
            ShopId = "10",
            MarketplaceType = MarketplaceType.Shopee,
            Status = "READY_TO_SHIP",
            StockDeducted = true,
            Lines = [new MarketplaceOrderLine { SkuCode = "SKU-1", Quantity = 2 }]
        };
        _orderRepository.Setup(r => r.GetByExternalIdAsync("ORD-C", "10", MarketplaceType.Shopee)).ReturnsAsync(existing);
        _stockService
            .Setup(s => s.RestoreLocalStockAsync("10", "SKU-1", 2, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync(12);

        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.Shopee);

        Assert.True(result.Status);
        Assert.Equal(1, result.LinesProcessed);
        Assert.False(existing.StockDeducted);
        Assert.Equal(status, existing.Status);
        _stockService.Verify(s => s.UpdatePlatformStockAsync("10", "SKU-1", 12, MarketplaceType.Shopee, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldNotRestoreTwice_WhenCancelledAgain()
    {
        var service = CreateService();
        var existing = new MarketplaceOrder
        {
            ExternalOrderId = "ORD-C",
            ShopId = "10",
            MarketplaceType = MarketplaceType.Shopee,
            Status = "IN_CANCEL",
            StockDeducted = false,
            Lines = [new MarketplaceOrderLine { SkuCode = "SKU-1", Quantity = 2 }]
        };
        _orderRepository.Setup(r => r.GetByExternalIdAsync("ORD-C", "10", MarketplaceType.Shopee)).ReturnsAsync(existing);

        var result = await service.ProcessWebhookOrderAsync(
            """{"code":3,"shop_id":10,"data":{"ordersn":"ORD-C","status":"CANCELLED"}}""", MarketplaceType.Shopee);

        Assert.True(result.Status);
        _stockService.Verify(s => s.RestoreLocalStockAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<MarketplaceType>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("111-222", "CAMISA-P", true, 111, 222)]
    [InlineData("111", "111-333", true, 111, 333)]
    [InlineData("111", "ABC-123", true, 111, 0)]
    [InlineData("111", "CAMISA-P", true, 111, 0)]
    [InlineData("abc", "x", false, 0, 0)]
    public void TryResolveShopeeItemAndModel_ShouldNotGuessModelFromSellerSku(
        string external, string sku, bool ok, long item, long model)
    {
        Assert.Equal(ok, MarketplaceStockService.TryResolveShopeeItemAndModel(external, sku, out var itemId, out var modelId));
        Assert.Equal(item, itemId);
        Assert.Equal(model, modelId);
    }

    [Theory]
    [InlineData("""{"error":"","message":"","response":{"success_list":[{"model_id":1}],"failure_list":[]}}""", null)]
    [InlineData("""{"error":"error_param","message":"invalid model"}""", "error_param: invalid model")]
    [InlineData("""{"error":"","response":{"failure_list":[{"model_id":1,"failed_reason":"model not exist"}]}}""", "model not exist")]
    public void ReadShopeeStockFailure_ShouldDetectErrorsReturnedWith200(string json, string? expected) =>
        Assert.Equal(expected, MarketplaceStockService.ReadShopeeStockFailure(json));

    [Theory]
    [InlineData(2)]
    [InlineData(12)]
    public async Task ProcessWebhookOrderAsync_ShouldDeactivateShop_OnAuthorizationPush(int code)
    {
        var service = CreateService();
        var json = "{\"code\":" + code + ",\"shop_id\":10,\"data\":{}}";

        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.Shopee);

        Assert.True(result.Status);
        _authService.Verify(a => a.DeactivateShopAsync("10", MarketplaceType.Shopee, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SyncMissingOrdersPolling_Shopee_ShouldRequestStatusAndFollowCursor()
    {
        var service = CreateService();
        _authService
            .Setup(a => a.GetValidTokenAsync("10", MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync("access-token");
        _orderRepository.Setup(r => r.ExistsAsync(It.IsAny<string>(), "10", MarketplaceType.Shopee)).ReturnsAsync(true);
        _orderRepository
            .Setup(r => r.GetByExternalIdAsync(It.IsAny<string>(), "10", MarketplaceType.Shopee))
            .ReturnsAsync((string id, string _, MarketplaceType _) => new MarketplaceOrder
            {
                ExternalOrderId = id,
                ShopId = "10",
                MarketplaceType = MarketplaceType.Shopee,
                Status = "READY_TO_SHIP",
                StockDeducted = true
            });

        var requested = new List<string>();
        _shopeeClient
            .Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, CancellationToken _) =>
            {
                requested.Add(url);
                var json = url.Contains("cursor=page2", StringComparison.Ordinal)
                    ? """{"error":"","response":{"order_list":[{"order_sn":"B","order_status":"SHIPPED"}],"more":false}}"""
                    : """{"error":"","response":{"order_list":[{"order_sn":"A","order_status":"READY_TO_SHIP"}],"more":true,"next_cursor":"page2"}}""";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            });

        var result = await service.SyncMissingOrdersPollingAsync("10", MarketplaceType.Shopee, 24);

        Assert.True(result.Status);
        Assert.Equal(2, requested.Count);
        Assert.All(requested, url => Assert.Contains("response_optional_fields=order_status", url, StringComparison.Ordinal));
        Assert.DoesNotContain(requested, url => url.Contains("get_order_detail", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldAcknowledgeUnknownPushCode()
    {
        var service = CreateService();

        var result = await service.ProcessWebhookOrderAsync("""{"code":4,"shop_id":10,"data":{"ordersn":"X"}}""", MarketplaceType.Shopee);

        Assert.True(result.Status);
        _orderRepository.Verify(r => r.GetByExternalIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MarketplaceType>()), Times.Never);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldDeductStock_WhenShopeeOrderIsNew()
    {
        // Arrange
        var service = CreateService();
        const string shopId = "10";
        const string orderSn = "ORD-NEW";
        var webhookJson =
            "{\"code\":3,\"shop_id\":" + shopId + ",\"data\":{\"ordersn\":\"" + orderSn + "\",\"status\":\"READY_TO_SHIP\"}}";

        _orderRepository
            .Setup(r => r.ExistsAsync(orderSn, shopId, MarketplaceType.Shopee))
            .ReturnsAsync(false);

        _authService
            .Setup(a => a.GetValidTokenAsync(shopId, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync("access-token");

        var orderDetailJson = """
            {
              "error": "",
              "message": "",
              "response": {
                "order_list": [
                  {
                    "order_sn": "ORD-NEW",
                    "order_status": "READY_TO_SHIP",
                    "item_list": [
                      {
                        "item_id": 1,
                        "model_id": 0,
                        "model_sku": "SKU-NEW",
                        "model_quantity_purchased": 2
                      }
                    ]
                  }
                ]
              }
            }
            """;

        _shopeeClient
            .Setup(c => c.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(orderDetailJson, System.Text.Encoding.UTF8, "application/json")
            });

        _stockService
            .Setup(s => s.DeductLocalStockAsync(shopId, "SKU-NEW", 2, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync(8);

        _stockService
            .Setup(s => s.UpdatePlatformStockAsync(shopId, "SKU-NEW", 8, MarketplaceType.Shopee, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _orderRepository
            .Setup(r => r.CreateAsync(It.IsAny<MarketplaceOrder>()))
            .ReturnsAsync((MarketplaceOrder o) => o);

        // Act
        var result = await service.ProcessWebhookOrderAsync(webhookJson, MarketplaceType.Shopee);

        // Assert
        Assert.True(result.Status);
        Assert.False(result.AlreadyProcessed);
        Assert.Equal(1, result.LinesProcessed);
        _stockService.Verify(s => s.DeductLocalStockAsync(shopId, "SKU-NEW", 2, MarketplaceType.Shopee, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessWebhookOrderAsync_ShouldReturnFailure_WhenTikTokPayloadMissingShopId()
    {
        // Arrange
        var service = CreateService();
        const string json = """{"type":"order_status_change","data":{"order_id":"55","order_status":"AWAITING_SHIPMENT"}}""";

        // Act
        var result = await service.ProcessWebhookOrderAsync(json, MarketplaceType.TikTokShop);

        // Assert
        Assert.False(result.Status);
        Assert.Contains("shop_id", result.Descricao, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SyncMissingOrdersPollingAsync_ShouldReturnFailure_WhenShopIdIsEmpty()
    {
        // Arrange
        var service = CreateService();

        // Act
        var result = await service.SyncMissingOrdersPollingAsync("", MarketplaceType.Shopee);

        // Assert
        Assert.False(result.Status);
    }
}
