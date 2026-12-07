using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.DriverStatus;
using Carina.Api.Services;
using Carina.Domain.DriverStatus;

using Microsoft.AspNetCore.Mvc;

namespace Carina.Api.Controllers.DriverStatus;

[ApiController]
[Route("api/driver/status")]
[EndpointEffect(EndpointEffect.Reading)]
public sealed class GetDriverStatusAction(DriverStatusService driverStatusService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<BaseResponder<DriverStatusResponder>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invoke(CancellationToken cancellationToken)
    {
        ServiceResult<DriverStatusSnapshot> result = await driverStatusService.GetStatusAsync(cancellationToken);

        return Ok(BaseResponder<DriverStatusResponder>.Success(
            DriverStatusResponder.Of(result.Data!)));
    }
}
