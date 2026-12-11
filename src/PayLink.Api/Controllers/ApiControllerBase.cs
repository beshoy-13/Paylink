using Microsoft.AspNetCore.Mvc;

namespace PayLink.Api.Controllers;

[ApiController]
// [Route("api/v1/[controller]")]
public abstract class ApiControllerBase : ControllerBase
{
    // Later: CurrentUserId (from the token claim), Problem(...) helpers mapping
    // domain errors to 400/404/409/422 with the reason strings from the user stories.
}