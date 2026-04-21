using System.Data;
using ClinicAdoNetApi.DTOs;
using Microsoft.Data.SqlClient;

namespace ClinicAdoNetApi.Services;

public sealed class AppointmentService : IAppointmentService
{
    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Scheduled",
        "Completed",
        "Cancelled",
    };

    private readonly string _connectionString;

    public AppointmentService(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<IReadOnlyList<AppointmentListDto>> GetAppointmentsAsync(string? status, string? patientLastName, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            """
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;
            """,
            connection);

        command.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = (object?)status ?? DBNull.Value;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 80).Value = (object?)patientLastName ?? DBNull.Value;

        var results = new List<AppointmentListDto>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new AppointmentListDto
            {
                IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Reason = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
            });
        }

        return results;
    }

    public async Task<AppointmentDetailsDto?> GetAppointmentDetailsAsync(int idAppointment, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            """
            SELECT
                a.IdAppointment,
                a.IdPatient,
                a.IdDoctor,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail,
                p.PhoneNumber AS PatientPhoneNumber,
                d.FirstName + N' ' + d.LastName AS DoctorFullName,
                d.LicenseNumber AS DoctorLicenseNumber,
                s.Name AS DoctorSpecializationName
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor
            JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;
            """,
            connection);

        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new AppointmentDetailsDto
        {
            IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
            IdPatient = reader.GetInt32(reader.GetOrdinal("IdPatient")),
            IdDoctor = reader.GetInt32(reader.GetOrdinal("IdDoctor")),
            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Reason = reader.GetString(reader.GetOrdinal("Reason")),
            InternalNotes = reader.IsDBNull(reader.GetOrdinal("InternalNotes")) ? null : reader.GetString(reader.GetOrdinal("InternalNotes")),
            CreatedAt = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
            PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
            PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
            PatientPhoneNumber = reader.GetString(reader.GetOrdinal("PatientPhoneNumber")),
            DoctorFullName = reader.GetString(reader.GetOrdinal("DoctorFullName")),
            DoctorLicenseNumber = reader.GetString(reader.GetOrdinal("DoctorLicenseNumber")),
            DoctorSpecializationName = reader.GetString(reader.GetOrdinal("DoctorSpecializationName")),
        };
    }

    public async Task<ServiceResult<int>> CreateAppointmentAsync(CreateAppointmentRequestDto request, CancellationToken cancellationToken)
    {
        var normalizedDate = NormalizeToUtc(request.AppointmentDate);

        if (request.IdPatient <= 0)
            return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "IdPatient must be a positive integer.");
        if (request.IdDoctor <= 0)
            return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "IdDoctor must be a positive integer.");
        if (normalizedDate < DateTime.UtcNow)
            return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "AppointmentDate cannot be in the past.");

        var reason = (request.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "Reason cannot be empty.");
        if (reason.Length > 250)
            return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "Reason must be at most 250 characters.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            if (!await ExistsActivePatientAsync(connection, transaction, request.IdPatient, cancellationToken))
                return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "Patient does not exist or is not active.");

            if (!await ExistsActiveDoctorAsync(connection, transaction, request.IdDoctor, cancellationToken))
                return ServiceResult<int>.Fail(StatusCodes.Status400BadRequest, "Doctor does not exist or is not active.");

            var hasConflict = await HasDoctorScheduleConflictAsync(connection, transaction, request.IdDoctor, normalizedDate, null, cancellationToken);
            if (hasConflict)
                return ServiceResult<int>.Fail(StatusCodes.Status409Conflict, "Doctor already has a scheduled appointment at the given time.");

            await using var insert = new SqlCommand(
                """
                INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason, InternalNotes)
                VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason, NULL);

                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """,
                connection,
                (SqlTransaction)transaction);

            insert.Parameters.Add("@IdPatient", SqlDbType.Int).Value = request.IdPatient;
            insert.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = request.IdDoctor;
            insert.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = normalizedDate;
            insert.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = reason;

            var newId = (int)(await insert.ExecuteScalarAsync(cancellationToken) ?? 0);
            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<int>.Ok(newId, StatusCodes.Status201Created);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<ServiceResult<object>> UpdateAppointmentAsync(int idAppointment, UpdateAppointmentRequestDto request, CancellationToken cancellationToken)
    {
        if (idAppointment <= 0)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "IdAppointment must be a positive integer.");
        if (request.IdPatient <= 0)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "IdPatient must be a positive integer.");
        if (request.IdDoctor <= 0)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "IdDoctor must be a positive integer.");

        var normalizedDate = NormalizeToUtc(request.AppointmentDate);
        if (normalizedDate < DateTime.UtcNow)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "AppointmentDate cannot be in the past.");

        var status = (request.Status ?? string.Empty).Trim();
        if (!AllowedStatuses.Contains(status))
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "Status must be one of: Scheduled, Completed, Cancelled.");

        var reason = (request.Reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "Reason cannot be empty.");
        if (reason.Length > 250)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "Reason must be at most 250 characters.");

        var internalNotes = request.InternalNotes?.Trim();
        if (internalNotes is { Length: > 500 })
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "InternalNotes must be at most 500 characters.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var current = await GetAppointmentCoreAsync(connection, transaction, idAppointment, cancellationToken);
            if (current is null)
                return ServiceResult<object>.Fail(StatusCodes.Status404NotFound, "Appointment not found.");

            if (!await ExistsActivePatientAsync(connection, transaction, request.IdPatient, cancellationToken))
                return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "Patient does not exist or is not active.");

            if (!await ExistsActiveDoctorAsync(connection, transaction, request.IdDoctor, cancellationToken))
                return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "Doctor does not exist or is not active.");

            var isChangingDate = current.Value.AppointmentDate != normalizedDate;
            if (current.Value.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase) && isChangingDate)
            {
                return ServiceResult<object>.Fail(StatusCodes.Status409Conflict, "Completed appointment date cannot be changed.");
            }

            var isChangingDoctorOrDate = current.Value.IdDoctor != request.IdDoctor || isChangingDate;
            if (isChangingDoctorOrDate)
            {
                var hasConflict = await HasDoctorScheduleConflictAsync(connection, transaction, request.IdDoctor, normalizedDate, idAppointment, cancellationToken);
                if (hasConflict)
                    return ServiceResult<object>.Fail(StatusCodes.Status409Conflict, "Doctor already has a scheduled appointment at the given time.");
            }

            await using var update = new SqlCommand(
                """
                UPDATE dbo.Appointments
                SET
                    IdPatient = @IdPatient,
                    IdDoctor = @IdDoctor,
                    AppointmentDate = @AppointmentDate,
                    Status = @Status,
                    Reason = @Reason,
                    InternalNotes = @InternalNotes
                WHERE IdAppointment = @IdAppointment;
                """,
                connection,
                (SqlTransaction)transaction);

            update.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
            update.Parameters.Add("@IdPatient", SqlDbType.Int).Value = request.IdPatient;
            update.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = request.IdDoctor;
            update.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = normalizedDate;
            update.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = status;
            update.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = reason;
            update.Parameters.Add("@InternalNotes", SqlDbType.NVarChar, 500).Value = (object?)internalNotes ?? DBNull.Value;

            await update.ExecuteNonQueryAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<object>.Ok(new { });
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<ServiceResult<object>> DeleteAppointmentAsync(int idAppointment, CancellationToken cancellationToken)
    {
        if (idAppointment <= 0)
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "IdAppointment must be a positive integer.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            """
            SELECT a.Status
            FROM dbo.Appointments a
            WHERE a.IdAppointment = @IdAppointment;
            """,
            connection);
        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        var statusObj = await command.ExecuteScalarAsync(cancellationToken);
        if (statusObj is null)
            return ServiceResult<object>.Fail(StatusCodes.Status404NotFound, "Appointment not found.");

        var status = (string)statusObj;
        if (status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
            return ServiceResult<object>.Fail(StatusCodes.Status409Conflict, "Completed appointment cannot be deleted.");

        await using var delete = new SqlCommand(
            "DELETE FROM dbo.Appointments WHERE IdAppointment = @IdAppointment;",
            connection);
        delete.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await delete.ExecuteNonQueryAsync(cancellationToken);
        return ServiceResult<object>.NoContent();
    }

    private static DateTime NormalizeToUtc(DateTime dt)
    {
        return dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        };
    }

    private static async Task<bool> ExistsActivePatientAsync(SqlConnection connection, IDbTransaction transaction, int idPatient, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "SELECT 1 FROM dbo.Patients WHERE IdPatient = @IdPatient AND IsActive = 1;",
            connection,
            (SqlTransaction)transaction);
        command.Parameters.Add("@IdPatient", SqlDbType.Int).Value = idPatient;

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }

    private static async Task<bool> ExistsActiveDoctorAsync(SqlConnection connection, IDbTransaction transaction, int idDoctor, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "SELECT 1 FROM dbo.Doctors WHERE IdDoctor = @IdDoctor AND IsActive = 1;",
            connection,
            (SqlTransaction)transaction);
        command.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = idDoctor;

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }

    private static async Task<bool> HasDoctorScheduleConflictAsync(SqlConnection connection, IDbTransaction transaction, int idDoctor, DateTime appointmentDateUtc, int? excludeAppointmentId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            SELECT 1
            FROM dbo.Appointments
            WHERE IdDoctor = @IdDoctor
              AND AppointmentDate = @AppointmentDate
              AND Status = N'Scheduled'
              AND (@ExcludeId IS NULL OR IdAppointment <> @ExcludeId);
            """,
            connection,
            (SqlTransaction)transaction);

        command.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = idDoctor;
        command.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = appointmentDateUtc;
        command.Parameters.Add("@ExcludeId", SqlDbType.Int).Value = (object?)excludeAppointmentId ?? DBNull.Value;

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }

    private static async Task<(int IdDoctor, DateTime AppointmentDate, string Status)?> GetAppointmentCoreAsync(SqlConnection connection, IDbTransaction transaction, int idAppointment, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            SELECT IdDoctor, AppointmentDate, Status
            FROM dbo.Appointments
            WHERE IdAppointment = @IdAppointment;
            """,
            connection,
            (SqlTransaction)transaction);

        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return (
            reader.GetInt32(reader.GetOrdinal("IdDoctor")),
            reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            reader.GetString(reader.GetOrdinal("Status"))
        );
    }
}

