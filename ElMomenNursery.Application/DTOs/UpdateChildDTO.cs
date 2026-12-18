using ElMomenNursery.Domain.Enums;
using ElMomenNursery.Domain.Entities;

namespace ElMomenNursery.Application.DTOs;

public class UpdateChildDTO
{
    public bool IsPartialUpdate { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public DateOnly EnrollmentDate { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public ChildGender? Gender { get; set; }
    public Shift? Shift { get; set; }
    public string FatherName { get; set; } = string.Empty;
    public string? FatherOccupation { get; set; }
    public string FatherPhone { get; set; } = string.Empty;
    public string? FatherWhatsApp { get; set; }
    public string MotherName { get; set; } = string.Empty;
    public string? MotherOccupation { get; set; }
    public string MotherPhone { get; set; } = string.Empty;
    public string? MotherWhatsApp { get; set; }
    public string? Notes { get; set; }
    public bool HasMedicalConditions { get; set; }
    public bool PreviouslyAttendedNursery { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
