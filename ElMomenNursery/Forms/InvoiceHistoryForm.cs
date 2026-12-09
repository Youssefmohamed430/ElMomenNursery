using System.Drawing;
using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Controls;
using ElMomenNursery.Domain.Enums;
using ElMomenNursery.Styling;
using Microsoft.Extensions.DependencyInjection;

namespace ElMomenNursery.Forms;

internal sealed class InvoiceHistoryForm : ResponsiveForm
{
    private readonly IServiceScopeFactory _scopes;
    private readonly Button _return = MainForm.CreateActionButton("إعادة الفاتورة", true);
    private readonly Button _refresh = MainForm.CreateActionButton("تحديث");
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RightToLeft = RightToLeft.Yes, RowHeadersVisible = false };
    private readonly TextBox _details = new() { Dock = DockStyle.Bottom, Height = 150, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, RightToLeft = RightToLeft.Yes };

    public InvoiceHistoryForm(IServiceScopeFactory scopes, UserSession? session = null)
    {
        _scopes = scopes; Text = "سجل الفواتير"; Size = new Size(1050, 650); MinimumSize = new Size(800, 480);
        StartPosition = FormStartPosition.CenterParent; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        BackColor = BrandPalette.AppBackground;
        _grid.Columns.AddRange([
            new DataGridViewTextBoxColumn { HeaderText = "رقم الفاتورة" }, new DataGridViewTextBoxColumn { HeaderText = "التاريخ" },
            new DataGridViewTextBoxColumn { HeaderText = "العميل" }, new DataGridViewTextBoxColumn { HeaderText = "الإجمالي" },
            new DataGridViewTextBoxColumn { HeaderText = "الحالة" }, new DataGridViewTextBoxColumn { HeaderText = "طريقة الدفع" },
            new DataGridViewTextBoxColumn { HeaderText = "مرجع الدفع" }
        ]);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, FlowDirection = FlowDirection.RightToLeft, WrapContents = true, Padding = new Padding(6) };
        _return.Visible = session?.HasPermission("Finance.ManageIncome") == true || session?.HasPermission("Inventory.Manage") == true || session?.HasPermission("Payments.Edit") == true;
        toolbar.Controls.AddRange([_return, _refresh]);
        Controls.Add(_grid); Controls.Add(_details); Controls.Add(toolbar);
        _grid.SelectionChanged += (_, _) => { ShowDetails(); UpdateReturnEnabled(); };
        _refresh.Click += (_, _) => _ = UiGuard.RunAsync(this, "InvoiceHistory.Refresh", LoadInvoicesAsync);
        _return.Click += (_, _) => _ = UiGuard.RunAsync(this, "InvoiceHistory.Return", ReturnSelectedAsync);
        Load += (_, _) => _ = UiGuard.RunAsync(this, "InvoiceHistory.Load", LoadInvoicesAsync);
    }

    private async Task LoadInvoicesAsync()
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().GetInvoicesAsync();
            if (result.IsFailure) { ResultPresenter.Present(this, "الفواتير", result); return; }
            _grid.Rows.Clear();
            foreach (var invoice in result.Value)
            {
                var row = _grid.Rows.Add(invoice.InvoiceNumber, invoice.InvoiceDate.ToString("dd/MM/yyyy"), invoice.CustomerName,
                    invoice.TotalAmount.ToString("N2") + " ج.م", StatusName(invoice.Status), PaymentMethodName(invoice.PaymentMethod), invoice.PaymentReference ?? "—");
                _grid.Rows[row].Tag = invoice;
            }
            if (_grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
            UpdateReturnEnabled();
        }
        catch (Exception ex)
        {
            Serilog.Log.ForContext<InvoiceHistoryForm>().Error(ex, "Invoice history load failed");
            AppDialog.ShowInformation(this, "الفواتير", "تعذر تحميل سجل الفواتير.");
        }
    }

    private async Task ReturnSelectedAsync()
    {
        if (!_return.Visible || _grid.SelectedRows.Count == 0 || _grid.SelectedRows[0].Tag is not InvoiceListItemDto invoice || invoice.Status != InvoiceStatus.Posted) return;
        using var prompt = new ResponsiveForm { Text = "سبب الإعادة", Width = 430, Height = 170, StartPosition = FormStartPosition.CenterParent, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true };
        var reason = new TextBox { Left = 20, Top = 20, Width = 370 };
        var accept = new Button { Text = "متابعة", Left = 250, Top = 65, Width = 140, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "رجوع", Left = 140, Top = 65, Width = 90, DialogResult = DialogResult.Cancel };
        prompt.Controls.AddRange([reason, accept, cancel]); prompt.AcceptButton = accept; prompt.CancelButton = cancel;
        if (prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(reason.Text)) return;
        if (!AppDialog.Confirm(this, "تأكيد الإعادة", $"سيتم إعادة فاتورة {invoice.InvoiceNumber} بمبلغ {invoice.TotalAmount:N2} ج.م عن يوم {invoice.InvoiceDate:dd/MM/yyyy} واستعادة الأصناف للمخزون. هل تريد المتابعة؟")) return;
        await using var scope = _scopes.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().ReturnInvoiceAsync(invoice.Id, reason.Text);
        if (ResultPresenter.Present(this, "إعادة الفاتورة", result)) await LoadInvoicesAsync();
    }

    private void UpdateReturnEnabled() => _return.Enabled = _return.Visible && _grid.SelectedRows.Count > 0
        && _grid.SelectedRows[0].Tag is InvoiceListItemDto { Status: InvoiceStatus.Posted };

    private void ShowDetails()
    {
        if (_grid.SelectedRows.Count == 0 || _grid.SelectedRows[0].Tag is not InvoiceListItemDto invoice) return;
        _details.Text = string.Join(Environment.NewLine, invoice.Lines.Select(x => $"{x.Description} — {x.Quantity} × {x.UnitPrice:N2} = {x.Total:N2} ج.م"));
    }

    private static string StatusName(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "مسودة", InvoiceStatus.Posted => "مرحّلة", InvoiceStatus.Voided => "مُعادة", _ => status.ToString()
    };

    private static string PaymentMethodName(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "نقدًا", PaymentMethod.BankTransfer => "تحويل بنكي", _ => "أخرى"
    };
}
