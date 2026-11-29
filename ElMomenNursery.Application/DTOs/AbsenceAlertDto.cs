namespace ElMomenNursery.Application.DTOs;

public sealed record AbsenceAlertDto(Guid ChildId, string ChildName, string FatherPhone, string MotherPhone, DateOnly LastAttendanceDate, int AbsentDays);
