using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Ingest;

namespace Spotifyer.Functions.Functions;

/// <summary>Write endpoints: ingest a batch of plays (GDPR import) and store the login token.</summary>
public sealed class IngestFunctions(PlayIngestor ingestor, ITokenStore tokens)
{
    [Function("Import")]
    public async Task<IActionResult> Import(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "import")] HttpRequest req,
        CancellationToken ct)
    {
        var plays = await req.ReadFromJsonAsync<List<Play>>(ct);
        if (plays is null)
            return new BadRequestObjectResult("Expected a JSON array of plays.");

        var result = await ingestor.IngestBatchAsync(plays, ct);
        return new OkObjectResult(new IngestResponse { Inserted = result.Inserted, Deduped = result.Deduped });
    }

    [Function("AuthToken")]
    public async Task<IActionResult> AuthToken(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "auth/token")] HttpRequest req,
        CancellationToken ct)
    {
        var body = await req.ReadFromJsonAsync<TokenRequest>(ct);
        if (body is null || string.IsNullOrEmpty(body.ClientId) || body.Token is null)
            return new BadRequestObjectResult("clientId and token are required.");

        await tokens.SaveAsync(body.ClientId, body.Token, ct);
        return new OkObjectResult(new { stored = true });
    }
}