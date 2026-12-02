using ElMomenNursery.Domain.Enums;

namespace ElMomenNursery.Application.DTOs;

public class EmployeeDto
{
    public Guid Id { get; set; }
    public required string FullName { get; set; }
    public string? Qualification { get; set; }
    public int? GraduationYear { get; set; }
    public required bool HasExperience { get; set; }
    public required string NationalIdNumber { get; set; }
    public required string Address { get; set; }
    public required MaritalStatus MaritalStatus { get; set; }
    public required string Phone { get; set; }
    public string? AlternatePhone { get; set; }
    public required string JobDesignation { get; set; }
    public required DateOnly HireDate { get; set; }
    public string ShiftStartTime { get; set; } = "07:30";
    public required decimal Salary { get; set; }
    public decimal InsuranceFunds { get; set; }
    public bool HasSecondShift { get; set; }
    public string SecondShiftStartTime { get; set; } = "12:00";
    public decimal SecondShiftSalary { get; set; }
    public decimal SecondShiftInsuranceFunds { get; set; }
}
