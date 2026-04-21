using ClinicAdoNetApi.DTOs;
using ClinicAdoNetApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAdoNetApi.Controllers;

[ApiController]
[Route("api/appointments")]
public sealed class AppointmentsController : ControllerBase
{
    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Scheduled",
        "Completed",
        "Cancelled",
    };

    private readonly IAppointmentService _service;

    public AppointmentsController(IAppointmentService service)
    {
        _service = service;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<AppointmentListDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IEnumerable<AppointmentListDto>>> GetAppointments(
        [FromQuery] string? status,
        [FromQuery] string? patientLastName,
        CancellationToken cancellationToken)
    {
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        patientLastName = string.IsNullOrWhiteSpace(patientLastName) ? null : patientLastName.Trim();

        if (status is not null && !AllowedStatuses.Contains(status))
        {
            return BadRequest(new ErrorResponseDto
            {
                Message = "Invalid status. Allowed values: Scheduled, Completed, Cancelled."
            });
        }

        var result = await _service.GetAppointmentsAsync(status, patientLastName, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{idAppointment:int}")]
    [ProducesResponseType(typeof(AppointmentDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppointmentDetailsDto>> GetAppointmentDetails(int idAppointment, CancellationToken cancellationToken)
    {
        var result = await _service.GetAppointmentDetailsAsync(idAppointment, cancellationToken);
        if (result is null)
        {
            return NotFound(new ErrorResponseDto { Message = "Appointment not found." });
        }

        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAppointment([FromBody] CreateAppointmentRequestDto request, CancellationToken cancellationToken)
    {
        var result = await _service.CreateAppointmentAsync(request, cancellationToken);

        if (result.Error is not null)
            return StatusCode(result.StatusCode, result.Error);

        var newId = result.Value;
        return CreatedAtAction(nameof(GetAppointmentDetails), new { idAppointment = newId }, new { idAppointment = newId });
    }

    [HttpPut("{idAppointment:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateAppointment(int idAppointment, [FromBody] UpdateAppointmentRequestDto request, CancellationToken cancellationToken)
    {
        var result = await _service.UpdateAppointmentAsync(idAppointment, request, cancellationToken);

        if (result.Error is not null)
            return StatusCode(result.StatusCode, result.Error);

        return Ok();
    }

    [HttpDelete("{idAppointment:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteAppointment(int idAppointment, CancellationToken cancellationToken)
    {
        var result = await _service.DeleteAppointmentAsync(idAppointment, cancellationToken);

        if (result.Error is not null)
            return StatusCode(result.StatusCode, result.Error);

        return NoContent();
    }
}

