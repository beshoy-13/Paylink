using System.Security.Claims;

using PayLink.SharedKernel;

namespace PayLink.Api.Common;

public sealed class HttpCurrentActor : ICurrentActor
{
    private readonly IHttpContextAccessor _http;
    public HttpCurrentActor(IHttpContextAccessor http) => _http = http;

    public Guid? ActorAccountId =>
        Guid.TryParse(_http.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id
            : null;
}