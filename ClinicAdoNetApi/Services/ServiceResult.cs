using ClinicAdoNetApi.DTOs;

namespace ClinicAdoNetApi.Services;

public sealed class ServiceResult<T>
{
    private ServiceResult(int statusCode, T? value, ErrorResponseDto? error)
    {
        StatusCode = statusCode;
        Value = value;
        Error = error;
    }

    public int StatusCode { get; }
    public T? Value { get; }
    public ErrorResponseDto? Error { get; }

    public static ServiceResult<T> Ok(T value, int statusCode = StatusCodes.Status200OK) =>
        new(statusCode, value, null);

    public static ServiceResult<T> NoContent() =>
        new(StatusCodes.Status204NoContent, default, null);

    public static ServiceResult<T> Fail(int statusCode, string message) =>
        new(statusCode, default, new ErrorResponseDto { Message = message });
}

