using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ofertio.Business.Integrations.Orders;
using Ofertio.Business.Integrations.Webhooks;
using Ofertio.Core.Enums;
using Ofertio.Infrastructure.Services.Integrations.Orders;

namespace Ofertio.API.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/webhooks/shopee")]
public class ShopeeWebhookController : ControllerBase
{
    private readonly IMarketplaceWebhookSignatureVerifier _signatureVerifier;
    private readonly IMarketplaceOrderService _orderService;
    private readonly ShopeePushQueue _pushQueue;
    private readonly ILogger<ShopeeWebhookController> _logger;

    public ShopeeWebhookController(
        IMarketplaceWebhookSignatureVerifier signatureVerifier,
        IMarketplaceOrderService orderService,
        ShopeePushQueue pushQueue,
        ILogger<ShopeeWebhookController> logger)
    {
        _signatureVerifier = signatureVerifier;
        _orderService = orderService;
        _pushQueue = pushQueue;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> ReceiveAsync(CancellationToken cancellationToken)
    {
        var rawBody = await ReadRawBodyAsync();
        var authorization = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authorization))
        {
            authorization = Request.Headers["Authorization"].ToString();
        }

        if (!_signatureVerifier.VerifyShopeePush(rawBody, authorization))
        {
            _logger.LogWarning("Webhook Shopee rejeitado: assinatura inválida.");
            return Unauthorized(new { message = "Assinatura inválida." });
        }

        // A Shopee espera resposta rápida: com o worker no ar, só confirma e enfileira.
        if (_pushQueue.TryEnqueue(rawBody))
        {
            return Ok(new { status = true, descricao = "Push recebido." });
        }

        var result = await _orderService.ProcessWebhookOrderAsync(
            rawBody,
            MarketplaceType.Shopee,
            cancellationToken);

        // Payload desconhecido já volta como sucesso; falha aqui é transitória (ex.: API da Shopee fora),
        // então 503 deixa a Shopee reenviar.
        return result.Status
            ? Ok(result)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, result);
    }

    private async Task<string> ReadRawBodyAsync()
    {
        Request.EnableBuffering();
        Request.Body.Position = 0;
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        Request.Body.Position = 0;
        return body;
    }
}
