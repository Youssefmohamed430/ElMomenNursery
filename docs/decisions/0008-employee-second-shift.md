# Employee second shift

**Owner decision, 2026-12-02:** An employee may work one or two shifts. The employee record stores `HasSecondShift` plus separate start time, monthly salary, and insurance amount for shift two. Shift one continues to use the existing employee fields.

Payroll and employee attendance records carry `ShiftNumber` (1 or 2). Their identity and calculations are scoped to the employee and shift, so each shift can have its own monthly payroll record and daily attendance record. Monthly payroll generation creates the applicable shift records. Existing rows migrate with shift number 1.
