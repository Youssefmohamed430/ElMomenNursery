using System.Drawing;
using System.Globalization;
using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Controls;
using ElMomenNursery.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace ElMomenNursery.Forms;

internal sealed class InventorySalesReportForm : ResponsiveForm
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IExcelExportService _excel;
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Width = 140 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Width = 140 };
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RightToLeft = RightToLeft.Yes, RowHeadersVisible = false };
    private readonly Label _summary = new() { Dock = DockStyle.Bottom, Height = 38, TextAlign = ContentAlignment.MiddleRight };
    private IReadOnlyList<InventorySalesSummaryDto> _rows = [];

    public InventorySalesReportForm(IServiceScopeFactory scopes, IExcelExportService excel)
    {
        _scopes = scopes; _excel = excel;
        Text = "مبيعات المنتجات"; Size = new Size(900, 600); MinimumSize = new Size(720, 450);
        StartPosition = FormStartPosition.CenterParent; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        BackColor = Color.FromArgb(245, 248, 246);
        _from.Value = _to.Value = DateTime.Today;
        _grid.Columns.AddRange([
            new DataGridViewTextBoxColumn { HeaderText = "المنتج" },
            new DataGridViewTextBoxColumn { HeaderText = "الكمية المباعة" },
            new DataGridViewTextBoxColumn { HeaderText = "إجمالي المبيعات" }
        ]);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 58, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(8) };
        var fromLabel = new Label { Text = "من", AutoSize = true, Padding = new Padding(0, 9, 0, 0) };
        var toLabel = new Label { Text = "إلى", AutoSize = true, Padding = new Padding(0, 9, 0, 0) };
        var apply = MainForm.CreateActionButton("عرض المبيعات", true);
        var export = MainForm.CreateActionButton("تصدير Excel");
        apply.Click += (_, _) => _ = UiGuard.RunAsync(this, "InventorySalesReport.Load", LoadSalesAsync);
        export.Click += (_, _) => _ = UiGuard.RunAsync(this, "InventorySalesReport.Export", ExportAsync);
        toolbar.Controls.AddRange([fromLabel, _from, toLabel, _to, apply, export]);
        Controls.Add(_grid); Controls.Add(_summary); Controls.Add(toolbar);
        Load += (_, _) => _ = UiGuard.RunAsync(this, "InventorySalesReport.InitialLoad", LoadSalesAsync);
    }

    private async Task LoadSalesAsync()
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().GetInventorySalesSummaryAsync(
                DateOnly.FromDateTime(_from.Value), DateOnly.FromDateTime(_to.Value));
            if (result.IsFailure) { ResultPresenter.Present(this, "مبيعات المنتجات", result); return; }
            _rows = result.Value;
            _grid.Rows.Clear();
            foreach (var row in _rows)
                _grid.Rows.Add(row.ItemName, row.QuantitySold.ToString("N0", CultureInfo.CurrentCulture), row.SalesTotal.ToString("N2", CultureInfo.CurrentCulture) + " ج.م");
            _summary.Text = $"عدد المنتجات المباعة: {_rows.Count}  |  إجمالي القطع: {_rows.Sum(x => x.QuantitySold):N0}  |  قيمة المبيعات: {_rows.Sum(x => x.SalesTotal):N2} ج.م";
        }
        catch { AppDialog.ShowInformation(this, "مبيعات المنتجات", "تعذر تحميل المبيعات للفترة المحددة."); }
    }

    private async Task ExportAsync()
    {
        var filter = $"من {_from.Value:dd/MM/yyyy} إلى {_to.Value:dd/MM/yyyy}";
        using var picker = new SaveFileDialog { Title = "تصدير مبيعات المنتجات", Filter = "ملف Excel (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx", AddExtension = true, FileName = $"مبيعات_المنتجات_{DateTime.Now:yyyyMMdd_HHmm}.xlsx", OverwritePrompt = true };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            IReadOnlyList<IReadOnlyList<string?>> rows = _rows.Select(x => (IReadOnlyList<string?>)
                new string?[] { x.ItemName, x.QuantitySold.ToString(CultureInfo.CurrentCulture), x.SalesTotal.ToString("N2", CultureInfo.CurrentCulture) }).ToArray();
            var data = new ExcelExportData("مبيعات المنتجات", ["المنتج", "الكمية المباعة", "إجمالي المبيعات"], rows,
                $"مبيعات المنتجات ({filter})", filter);
            var result = await _excel.ExportAsync(data, picker.FileName);
            ResultPresenter.Present(this, "تصدير مبيعات المنتجات", result);
        }
        catch { AppDialog.ShowInformation(this, "تصدير مبيعات المنتجات", "تعذر إنشاء ملف Excel."); }
    }
}
