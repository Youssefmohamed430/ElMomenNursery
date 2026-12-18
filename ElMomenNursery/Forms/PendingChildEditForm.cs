using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace ElMomenNursery.Forms;

/// <summary>Edits the data available on a pending child registration without completing it.</summary>
public sealed class PendingChildEditForm : Form
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ChildDto _child;
    private readonly TextBox _name = new() { Dock = DockStyle.Fill, MaxLength = 100, RightToLeft = RightToLeft.Yes };
    private readonly ComboBox _shift = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _classroom = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _save = new() { Text = "حفظ", AutoSize = true };

    public PendingChildEditForm(IServiceScopeFactory scopes, ChildDto child, bool canManageClasses)
    {
        _scopes = scopes;
        _child = child;
        Text = "تعديل بيانات التسجيل المبدئي";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Padding = new Padding(18);

        _name.Text = child.FullName;
        _shift.Items.AddRange([new ShiftOption(Shift.Morning, "فترة صباحية"), new ShiftOption(Shift.Afternoon, "فترة مسائية"),
            new ShiftOption(Shift.FullDay, "يوم كامل"), new ShiftOption(Shift.PeriodAndAHalf, "فترة ونصف")]);
        _shift.SelectedItem = _shift.Items.Cast<ShiftOption>().Single(x => x.Value == child.Shift);
        _classroom.Enabled = canManageClasses;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 4, Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        AddRow(layout, 0, "اسم الطفل", _name);
        AddRow(layout, 1, "الفترة", _shift);
        if (canManageClasses) AddRow(layout, 2, "الفصل", _classroom);
        _save.Click += async (_, _) => await SaveAsync(canManageClasses);
        var cancel = new Button { Text = "إلغاء", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, RightToLeft = RightToLeft.Yes };
        buttons.Controls.AddRange([_save, cancel]);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = _save;
        CancelButton = cancel;
        Shown += async (_, _) => await LoadClassroomAsync(canManageClasses);
    }

    private async Task LoadClassroomAsync(bool enabled)
    {
        if (!enabled) return;
        await using var scope = _scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IClassroomService>();
        _classroom.Items.Add(new ClassroomOption(null, "بدون فصل"));
        var rooms = await service.GetClassroomsAsync();
        if (rooms.IsFailure) { ShowError(rooms.Error.Description); return; }
        foreach (var room in rooms.Value) _classroom.Items.Add(new ClassroomOption(room.Id, room.Name));
        var current = await service.GetChildClassroomsAsync(_child.Id);
        if (current.IsFailure) { ShowError(current.Error.Description); return; }
        _classroom.SelectedItem = _classroom.Items.Cast<ClassroomOption>().FirstOrDefault(x => x.Id == current.Value.FirstOrDefault())
            ?? (ClassroomOption)_classroom.Items[0]!;
    }

    private async Task SaveAsync(bool canManageClasses)
    {
        var name = _name.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) { ShowError("اسم الطفل مطلوب."); return; }
        _save.Enabled = false;
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var children = scope.ServiceProvider.GetRequiredService<IChildService>();
            var updated = await children.UpdateChildAsync(_child.Id, new UpdateChildDTO
            {
                IsPartialUpdate = true,
                FullName = name,
                Shift = ((ShiftOption)_shift.SelectedItem!).Value
            });
            if (updated.IsFailure) { ShowError(updated.Error.Description); return; }
            if (canManageClasses)
            {
                var classService = scope.ServiceProvider.GetRequiredService<IClassroomService>();
                var current = await classService.GetChildClassroomsAsync(_child.Id);
                if (current.IsFailure) { ShowError(current.Error.Description); return; }
                var selectedId = (_classroom.SelectedItem as ClassroomOption)?.Id;
                var requestedIds = new List<Guid>();
                if (selectedId.HasValue) requestedIds.Add(selectedId.Value);
                requestedIds.AddRange(current.Value.Where(id => id != selectedId));
                var assignment = await classService.SetChildClassroomsAsync(_child.Id, requestedIds, DateOnly.FromDateTime(DateTime.Today));
                if (assignment.IsFailure) { ShowError(assignment.Error.Description); return; }
            }
            DialogResult = DialogResult.OK;
            Close();
        }
        catch { ShowError("تعذر حفظ التعديل. أعد المحاولة."); }
        finally { if (!IsDisposed) _save.Enabled = true; }
    }

    private static void AddRow(TableLayoutPanel layout, int row, string label, Control input)
    {
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Right | AnchorStyles.Top }, 0, row);
        layout.Controls.Add(input, 1, row);
    }

    private void ShowError(string text) => MessageBox.Show(this, text, "تعديل بيانات الطفل", MessageBoxButtons.OK,
        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);

    private sealed record ShiftOption(Shift Value, string Name) { public override string ToString() => Name; }
    private sealed record ClassroomOption(Guid? Id, string Name) { public override string ToString() => Name; }
}
