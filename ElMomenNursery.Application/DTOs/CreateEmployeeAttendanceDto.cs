using ElMomenNursery.Domain.Enums;

namespace ElMomenNursery.Application.DTOs;

public class CreateEmployeeAttendanceDto
{
    public Guid EmployeeId { get; set; }
    public int ShiftNumber { get; set; } = 1;
    public DateOnly AttendanceDate { get; set; }
    public DateTimeOffset? CheckInTime { get; set; }
    public DateTimeOffset? CheckOutTime { get; set; }
    public AttendanceStatus Status { get; set; }
    public string? Notes { get; set; }
}
