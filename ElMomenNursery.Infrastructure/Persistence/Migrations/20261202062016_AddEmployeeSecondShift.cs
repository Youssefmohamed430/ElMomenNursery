using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElMomenNursery.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeSecondShift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_EmployeeAttendances_Employee_Date",
                table: "EmployeeAttendances");

            migrationBuilder.AddColumn<int>(
                name: "ShiftNumber",
                table: "PayrollRecords",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "HasSecondShift",
                table: "Employees",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "SecondShiftInsuranceFunds",
                table: "Employees",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SecondShiftSalary",
                table: "Employees",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "SecondShiftStartTime",
                table: "Employees",
                type: "TEXT",
                maxLength: 5,
                nullable: false,
                defaultValue: "12:00");

            migrationBuilder.AddColumn<int>(
                name: "ShiftNumber",
                table: "EmployeeAttendances",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "UX_EmployeeAttendances_Employee_Date_Shift",
                table: "EmployeeAttendances",
                columns: new[] { "EmployeeId", "AttendanceDate", "ShiftNumber" },
                unique: true,
                filter: "\"IsDeleted\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_EmployeeAttendances_Employee_Date_Shift",
                table: "EmployeeAttendances");

            migrationBuilder.DropColumn(
                name: "ShiftNumber",
                table: "PayrollRecords");

            migrationBuilder.DropColumn(
                name: "HasSecondShift",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SecondShiftInsuranceFunds",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SecondShiftSalary",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SecondShiftStartTime",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "ShiftNumber",
                table: "EmployeeAttendances");

            migrationBuilder.CreateIndex(
                name: "UX_EmployeeAttendances_Employee_Date",
                table: "EmployeeAttendances",
                columns: new[] { "EmployeeId", "AttendanceDate" },
                unique: true,
                filter: "\"IsDeleted\" = 0");
        }
    }
}
