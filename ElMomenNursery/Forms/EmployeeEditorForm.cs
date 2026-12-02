using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Domain.Enums;
using ElMomenNursery.Controls;
using System.Globalization;
using Serilog;
using Microsoft.Extensions.DependencyInjection;

namespace ElMomenNursery.Forms;

public sealed class EmployeeEditorForm : ResponsiveForm
{
    private sealed record ShiftTimeChoice(string Value, string Label) { public override string ToString() => Label; }
    private static readonly ILogger _log = Log.ForContext<EmployeeEditorForm>();
    private readonly IServiceScopeFactory _scopes;
    private readonly EmployeeDto? _employee;

    private readonly TextBox _fullName = CreateTextBox(150);
    private readonly TextBox _qualification = CreateTextBox(120);
    private readonly TextBox _graduationYear = CreateTextBox(4);
    private readonly ComboBox _maritalStatus = CreateMaritalStatusPicker();
    private readonly TextBox _nationalId = CreateTextBox(50);
    private readonly TextBox _phone = CreateTextBox(50);
    private readonly TextBox _alternatePhone = CreateTextBox(50);
    private readonly TextBox _address = CreateTextBox(250, multiline: true);
    private readonly ComboBox _jobDesignation = new() { DropDownStyle = ComboBoxStyle.DropDown, MaxLength = 100, RightToLeft = RightToLeft.Yes };
    private readonly DateTimePicker _hireDate = CreateDatePicker();
    private readonly ComboBox _shiftStartTime = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, RightToLeft = RightToLeft.Yes };
    private readonly TextBox _salary = CreateTextBox(30);
    private readonly TextBox _insuranceFunds = CreateTextBox(30);
    private readonly CheckBox _hasSecondShift = new() { Text = "يعمل فترتين", AutoSize = true, RightToLeft = RightToLeft.Yes };
    private readonly ComboBox _secondShiftStartTime = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, RightToLeft = RightToLeft.Yes };
    private readonly TextBox _secondShiftSalary = CreateTextBox(30);
    private readonly TextBox _secondShiftInsurance = CreateTextBox(30);
    private readonly Control _secondShiftSection;
    private readonly CheckBox _hasExperience = new() { Text = "لديه خبرة", AutoSize = true, RightToLeft = RightToLeft.Yes };
    private readonly Button _saveButton = CreateButton("حفظ", primary: true);

    public EmployeeEditorForm(IServiceScopeFactory scopes, EmployeeDto? employee = null)
    {
        _scopes = scopes;
        _employee = employee;
        Text = employee is null ? "إضافة موظف" : "تعديل بيانات الموظف";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(820, 620);
        Size = new Size(1020, 760);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.WhiteSmoke;

        var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14), BackColor = BackColor };
        var sections = new FlowLayoutPanel
        {
            Location = new Point(0, 0),
            Width = 950,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            RightToLeft = RightToLeft.Yes,
            BackColor = Color.Transparent
        };
        sections.Controls.Add(CreateSection("البيانات الشخصية", table =>
        {
            AddPair(table, "الاسم الكامل *", _fullName, "المؤهل", _qualification);
            AddPair(table, "سنة التخرج", _graduationYear, "الحالة الاجتماعية *", _maritalStatus);
        }));
        sections.Controls.Add(CreateSection("بيانات التواصل والهوية", table =>
        {
            AddPair(table, "الرقم القومي *", _nationalId, "الهاتف *", _phone);
            AddPair(table, "هاتف بديل", _alternatePhone, "العنوان *", _address);
        }));
        sections.Controls.Add(CreateSection("بيانات العمل", table =>
        {
            AddPair(table, "المسمى الوظيفي *", _jobDesignation, "موعد بداية الدوام *", _shiftStartTime);
            AddPair(table, "تاريخ التعيين *", _hireDate, "الراتب", _salary);
            AddPair(table, "مبلغ التأمين", _insuranceFunds, "الخبرة", _hasExperience);
            AddPair(table, "", _hasSecondShift, "", new Label());
        }));
        _secondShiftSection = CreateSection("بيانات الفترة الثانية", table =>
        {
            AddPair(table, "موعد البداية", _secondShiftStartTime, "الراتب الشهري", _secondShiftSalary);
            AddPair(table, "مبلغ التأمين", _secondShiftInsurance, "", new Label());
        });
        sections.Controls.Add(_secondShiftSection);
        content.Controls.Add(sections);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 62,
            FlowDirection = FlowDirection.LeftToRight,
            RightToLeft = RightToLeft.Yes,
            WrapContents = false,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = Color.White
        };
        _saveButton.Width = 130;
        var cancelButton = CreateButton("إلغاء");
        cancelButton.Width = 130;
        cancelButton.DialogResult = DialogResult.Cancel;
        _saveButton.Click += (_, _) => RunSafeEvent(() => SaveAsync(), "Save employee record");
        footer.Controls.Add(_saveButton);
        footer.Controls.Add(cancelButton);
        Controls.Add(content);
        Controls.Add(footer);
        AcceptButton = _saveButton;
        CancelButton = cancelButton;

        if (employee is not null) Populate(employee);
        _hasSecondShift.CheckedChanged += (_, _) => ToggleSecondShiftFields();
        ToggleSecondShiftFields();
        Shown += async (_, _) => { await LookupOptions.LoadAsync(_scopes, _jobDesignation, "JobDesignation", ["معلمة", "مساعدة معلمة", "مشرفة", "محاسب", "إدارية", "عامل خدمات"]); await LoadShiftStartTimesAsync(); };
    }

    private void Populate(EmployeeDto employee)
    {
        _fullName.Text = employee.FullName;
        _qualification.Text = employee.Qualification;
        _graduationYear.Text = employee.GraduationYear?.ToString() ?? string.Empty;
        _maritalStatus.SelectedItem = _maritalStatus.Items.Cast<MaritalStatusOption>().First(option => option.Value == employee.MaritalStatus);
        _nationalId.Text = employee.NationalIdNumber;
        _phone.Text = employee.Phone;
        _alternatePhone.Text = employee.AlternatePhone;
        _address.Text = employee.Address;
        _jobDesignation.Text = employee.JobDesignation;
        _hireDate.Value = employee.HireDate.ToDateTime(TimeOnly.MinValue);
        SelectShift(employee.ShiftStartTime);
        _salary.Text = employee.Salary.ToString("0.00", CultureInfo.CurrentCulture);
        _insuranceFunds.Text = employee.InsuranceFunds.ToString("0.00", CultureInfo.CurrentCulture);
        _hasSecondShift.Checked = employee.HasSecondShift;
        _secondShiftSalary.Text = employee.SecondShiftSalary.ToString("0.00", CultureInfo.CurrentCulture);
        _secondShiftInsurance.Text = employee.SecondShiftInsuranceFunds.ToString("0.00", CultureInfo.CurrentCulture);
        _hasExperience.Checked = employee.HasExperience;
    }

    private async Task LoadShiftStartTimesAsync()
    {
        IReadOnlyList<string> values = ["07:30", "12:00"];
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<ILookupService>().GetAsync("EmployeeShiftStartTime");
            if (result.IsSuccess && result.Value.Count > 0) values = result.Value.Select(x => x.Name).Distinct().ToArray();
        }
        catch (Exception ex) { _log.Warning(ex, "Could not load employee shift times; using defaults"); }

        _shiftStartTime.Items.Clear();
        foreach (var value in values)
            if (TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                var choice = new ShiftTimeChoice(value, $"{time:hh\\:mm} {(time.Hour < 12 ? "صباحًا" : "مساءً")}");
                _shiftStartTime.Items.Add(choice);
                _secondShiftStartTime.Items.Add(choice);
            }
        if (_employee is not null && !_shiftStartTime.Items.Cast<ShiftTimeChoice>().Any(x => x.Value == _employee.ShiftStartTime)
            && TimeOnly.TryParseExact(_employee.ShiftStartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var current))
            _shiftStartTime.Items.Add(new ShiftTimeChoice(_employee.ShiftStartTime, $"{current:hh\\:mm} (الموعد الحالي)"));
        if (_shiftStartTime.Items.Count == 0) _shiftStartTime.Items.Add(new ShiftTimeChoice("07:30", "07:30 صباحًا"));
        if (_secondShiftStartTime.Items.Count == 0) _secondShiftStartTime.Items.Add(new ShiftTimeChoice("12:00", "12:00 مساءً"));
        if (_employee is not null) SelectShift(_employee.ShiftStartTime); else _shiftStartTime.SelectedIndex = 0;
        SelectSecondShift(_employee?.SecondShiftStartTime ?? "12:00");
    }

    private void SelectSecondShift(string value)
    {
        var match = _secondShiftStartTime.Items.Cast<object>().OfType<ShiftTimeChoice>().FirstOrDefault(x => x.Value == value);
        if (match is not null) _secondShiftStartTime.SelectedItem = match;
        else if (_secondShiftStartTime.Items.Count > 0) _secondShiftStartTime.SelectedIndex = 0;
    }

    private void ToggleSecondShiftFields()
    {
        _secondShiftSection.Visible = _hasSecondShift.Checked;
    }

    private bool ReadSecondShiftAmounts(out decimal salary, out decimal insurance)
    {
        salary = insurance = 0;
        if (!_hasSecondShift.Checked) return true;
        if (!decimal.TryParse(NormalizeNumericInput(_secondShiftSalary.Text), NumberStyles.Number, CultureInfo.CurrentCulture, out salary) || salary < 0 ||
            !decimal.TryParse(NormalizeNumericInput(_secondShiftInsurance.Text), NumberStyles.Number, CultureInfo.CurrentCulture, out insurance) || insurance < 0)
        { ShowError("أدخل راتب وتأمين الفترة الثانية بشكل صحيح."); return false; }
        return true;
    }

    private void SelectShift(string value)
    {
        var match = _shiftStartTime.Items.Cast<object>().OfType<ShiftTimeChoice>().FirstOrDefault(x => x.Value == value);
        if (match is not null) _shiftStartTime.SelectedItem = match;
    }

    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(_fullName.Text) || string.IsNullOrWhiteSpace(_nationalId.Text) ||
            string.IsNullOrWhiteSpace(_phone.Text) || string.IsNullOrWhiteSpace(_address.Text) ||
            string.IsNullOrWhiteSpace(_jobDesignation.Text))
        {
            ShowError("املأ الحقول المطلوبة المعلّمة بنجمة.");
            return;
        }

        var salary = 0m;
        if (!string.IsNullOrWhiteSpace(_salary.Text) && (!decimal.TryParse(NormalizeNumericInput(_salary.Text), NumberStyles.Number, CultureInfo.CurrentCulture, out salary) || salary < 0))
        {
            _log.Warning("Employee salary input rejected; errorCode={ErrorCode}", "InvalidNumericInput");
            ShowError("أدخل راتبًا صحيحًا يساوي صفرًا أو اتركه فارغًا.");
            _salary.Focus();
            return;
        }

        int? graduationYear = null;
        var insuranceFunds = 0m;
        if (!string.IsNullOrWhiteSpace(_insuranceFunds.Text) && (!decimal.TryParse(NormalizeNumericInput(_insuranceFunds.Text), NumberStyles.Number, CultureInfo.CurrentCulture, out insuranceFunds) || insuranceFunds < 0))
        {
            ShowError("أدخل مبلغ تأمين صحيحًا يساوي صفرًا أو اتركه فارغًا.");
            _insuranceFunds.Focus();
            return;
        }
        if (!string.IsNullOrWhiteSpace(_graduationYear.Text))
        {
            if (!int.TryParse(NormalizeNumericInput(_graduationYear.Text), NumberStyles.Integer, CultureInfo.CurrentCulture, out var year))
            {
                _log.Warning("Employee graduation year input rejected; errorCode={ErrorCode}", "InvalidNumericInput");
                ShowError("أدخل سنة تخرج صحيحة أو اتركها فارغة.");
                _graduationYear.Focus();
                return;
            }
            graduationYear = year;
        }
        if (!ReadSecondShiftAmounts(out var secondSalary, out var secondInsurance)) return;

        _saveButton.Enabled = false;
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var employeeService = scope.ServiceProvider.GetRequiredService<IEmployeeService>();
            var maritalStatus = ((MaritalStatusOption)_maritalStatus.SelectedItem!).Value;
            if (_employee is null)
            {
                var result = await employeeService.CreateEmployee(new CreateEmployeeDto
                {
                    FullName = _fullName.Text.Trim(),
                    Qualification = OptionalText(_qualification.Text),
                    GraduationYear = graduationYear,
                    HasExperience = _hasExperience.Checked,
                    NationalIdNumber = _nationalId.Text.Trim(),
                    Address = _address.Text.Trim(),
                    MaritalStatus = maritalStatus,
                    Phone = _phone.Text.Trim(),
                    AlternatePhone = OptionalText(_alternatePhone.Text),
                    JobDesignation = _jobDesignation.Text.Trim(),
                    HireDate = DateOnly.FromDateTime(_hireDate.Value),
                    ShiftStartTime = (_shiftStartTime.SelectedItem as ShiftTimeChoice)?.Value ?? "07:30",
                    Salary = salary,
                    InsuranceFunds = insuranceFunds,
                    HasSecondShift = _hasSecondShift.Checked,
                    SecondShiftStartTime = (_secondShiftStartTime.SelectedItem as ShiftTimeChoice)?.Value ?? "12:00",
                    SecondShiftSalary = secondSalary,
                    SecondShiftInsuranceFunds = secondInsurance
                });
                if (!ResultPresenter.Present(this, "الموظفون", result)) return;
            }
            else
            {
                var result = await employeeService.UpdateEmployee(_employee.Id, new UpdateEmployeeDto
                {
                    FullName = _fullName.Text.Trim(),
                    Qualification = OptionalText(_qualification.Text),
                    GraduationYear = graduationYear,
                    HasExperience = _hasExperience.Checked,
                    NationalIdNumber = _nationalId.Text.Trim(),
                    Address = _address.Text.Trim(),
                    MaritalStatus = maritalStatus,
                    Phone = _phone.Text.Trim(),
                    AlternatePhone = OptionalText(_alternatePhone.Text),
                    JobDesignation = _jobDesignation.Text.Trim(),
                    HireDate = DateOnly.FromDateTime(_hireDate.Value),
                    ShiftStartTime = (_shiftStartTime.SelectedItem as ShiftTimeChoice)?.Value ?? "07:30",
                    Salary = salary,
                    InsuranceFunds = insuranceFunds,
                    HasSecondShift = _hasSecondShift.Checked,
                    SecondShiftStartTime = (_secondShiftStartTime.SelectedItem as ShiftTimeChoice)?.Value ?? "12:00",
                    SecondShiftSalary = secondSalary,
                    SecondShiftInsuranceFunds = secondInsurance
                });
                if (!ResultPresenter.Present(this, "الموظفون", result)) return;
            }

            if (IsDisposed) return;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (InvalidOperationException exception)
        {
            _log.Warning(exception, "Failed to save employee because of a business rule; employeeId={EmployeeId}", _employee?.Id);
            ShowError("الرقم القومي مسجل لموظف آخر.");
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Failed to save employee; employeeId={EmployeeId}", _employee?.Id);
            ShowError("تعذر حفظ بيانات الموظف. راجع القيم المدخلة، وتأكد أن الرقم القومي غير مسجل من قبل.");
        }
        finally
        {
            if (!IsDisposed) _saveButton.Enabled = true;
        }
    }

    private static string NormalizeNumericInput(string value)
    {
        var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var groupSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator;
        var chars = value.Trim().Select(character => character switch
        {
            >= '\u0660' and <= '\u0669' => (char)('0' + character - '\u0660'),
            >= '\u06F0' and <= '\u06F9' => (char)('0' + character - '\u06F0'),
            _ => character
        }).ToArray();
        return new string(chars).Replace("٫", decimalSeparator, StringComparison.Ordinal)
            .Replace("٬", groupSeparator, StringComparison.Ordinal);
    }

    private async void RunSafeEvent(Func<Task> work, string operation)
    {
        try
        {
            await work();
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Unhandled employee form event failure; operation={Operation}", operation);
            if (!IsDisposed) ShowError("تعذر إكمال العملية. أعد المحاولة.");
        }
    }

    private static GroupBox CreateSection(string title, Action<TableLayoutPanel> build)
    {
        var group = new GroupBox
        {
            Text = title,
            Width = 940,
            Height = 120,
            Padding = new Padding(12),
            Margin = new Padding(0, 0, 0, 10),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold)
        };
        var table = new TableLayoutPanel
        {
            ColumnCount = 4,
            AutoSize = false,
            Dock = DockStyle.Fill,
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(6),
            Font = new Font("Segoe UI", 9.5F)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        build(table);
        group.Height = Math.Max(90, table.RowStyles.Cast<RowStyle>().Sum(style => (int)style.Height) + 42);
        group.Controls.Add(table);
        return group;
    }

    private static void AddPair(TableLayoutPanel table, string firstLabel, Control first, string secondLabel, Control second)
    {
        var row = table.RowCount++;
        var height = Math.Max(46, Math.Max(first.Height, second.Height) + 8);
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        table.Controls.Add(CreateLabel(firstLabel), 0, row);
        table.Controls.Add(PrepareField(first), 1, row);
        table.Controls.Add(CreateLabel(secondLabel), 2, row);
        table.Controls.Add(PrepareField(second), 3, row);
    }

    private static Label CreateLabel(string text) => new()
    {
        Text = text,
        Width = 120,
        Height = 40,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleRight,
        RightToLeft = RightToLeft.Yes
    };

    private static Control PrepareField(Control control)
    {
        control.Margin = new Padding(4);
        if (control is TextBox or ComboBox or DateTimePicker) control.Dock = DockStyle.Fill;
        return control;
    }

    private static TextBox CreateTextBox(int maxLength, bool multiline = false) => new()
    {
        MaxLength = maxLength,
        Multiline = multiline,
        Height = multiline ? 64 : 34,
        ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
        RightToLeft = RightToLeft.Yes,
        Font = new Font("Segoe UI", 10F)
    };

    private static ComboBox CreateMaritalStatusPicker()
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, RightToLeft = RightToLeft.Yes, Font = new Font("Segoe UI", 10F) };
        combo.Items.AddRange(Enum.GetValues<MaritalStatus>().Select(value => new MaritalStatusOption(value, value switch
        {
            MaritalStatus.Single => "أعزب/عزباء",
            MaritalStatus.Married => "متزوج/ة",
            MaritalStatus.Divorced => "مطلق/ة",
            MaritalStatus.Widowed => "أرمل/ة",
            _ => value.ToString()
        })).ToArray());
        combo.SelectedIndex = 0;
        return combo;
    }

    private static DateTimePicker CreateDatePicker() => new()
    {
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "dd/MM/yyyy",
        Value = DateTime.Today,
        MinDate = new DateTime(1900, 1, 1),
        MaxDate = new DateTime(2100, 12, 31),
        RightToLeft = RightToLeft.Yes,
        RightToLeftLayout = true,
        Font = new Font("Segoe UI", 10F)
    };

    private static Button CreateButton(string text, bool primary = false) => new()
    {
        Text = text,
        Height = 40,
        FlatStyle = FlatStyle.Flat,
        BackColor = primary ? Color.FromArgb(44, 120, 85) : Color.White,
        ForeColor = primary ? Color.White : Color.FromArgb(35, 55, 45),
        UseVisualStyleBackColor = false,
        RightToLeft = RightToLeft.Yes,
        Font = new Font("Segoe UI", 9.5F, primary ? FontStyle.Bold : FontStyle.Regular)
    };

    private void ShowError(string message) => MessageBox.Show(this, message, "مراجعة بيانات الموظف",
        MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1,
        MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);

    private static string? OptionalText(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record MaritalStatusOption(MaritalStatus Value, string Name)
    {
        public override string ToString() => Name;
    }
}
