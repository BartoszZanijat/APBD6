using ClinicAdoNetApi.DTOs;

namespace ClinicAdoNetApi.Services;

public interface IAppointmentService
{
    Task<IReadOnlyList<AppointmentListDto>> GetAppointmentsAsync(string? status, string? patientLastName, CancellationToken cancellationToken);
    Task<AppointmentDetailsDto?> GetAppointmentDetailsAsync(int idAppointment, CancellationToken cancellationToken);

    Task<ServiceResult<int>> CreateAppointmentAsync(CreateAppointmentRequestDto request, CancellationToken cancellationToken);
    Task<ServiceResult<object>> UpdateAppointmentAsync(int idAppointment, UpdateAppointmentRequestDto request, CancellationToken cancellationToken);
    Task<ServiceResult<object>> DeleteAppointmentAsync(int idAppointment, CancellationToken cancellationToken);
}

