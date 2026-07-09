using Microsoft.AspNetCore.Mvc;
using TradingCompanion.BuildingBlocks.Responses;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Base controller with standardized response helpers.
/// All API controllers inherit from this.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public abstract class BaseApiController : ControllerBase
{
    /// <summary>Return 200 OK with mapped data.</summary>
    protected IActionResult Ok<T>(T data, string message = "Success")
    {
        var response = ApiResponseFactory.Success(data, message);
        return StatusCode(200, response);
    }

    /// <summary>Return 201 Created with mapped data.</summary>
    protected IActionResult Created<T>(T data, string message = "Created successfully")
    {
        var response = ApiResponseFactory.Success(data, message, 201);
        return StatusCode(201, response);
    }

    /// <summary>Return 204 No Content.</summary>
    protected new IActionResult NoContent()
    {
        return StatusCode(204);
    }
}
