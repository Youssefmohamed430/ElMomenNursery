using ClosedXML.Excel;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Domain.Abstractions;
using Serilog;
using System.Diagnostics;
using System.Globalization;

namespace ElMomenNursery.Infrastructure.Spreadsheet;

public sealed class ExcelExportService : IExcelExportService
{
    public async Task<Result> ExportAttendanceSheetAsync(AttendanceSheetExportData data, string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (data.EndDate < data.StartDate || data.EndDate.DayNumber - data.StartDate.DayNumber > 366)
            return CommonErrors.InvalidRequest;

        var targetFolder = Path.GetDirectoryName(filePath) ?? string.Empty;
        var timer = Stopwatch.StartNew();
        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();
                var worksheet = workbook.Worksheets.Add("كشف الحضور");
                worksheet.RightToLeft = true;

                var dates = Enumerable.Range(0, data.EndDate.DayNumber - data.StartDate.DayNumber + 1)
                    .Select(data.StartDate.AddDays)
                    .Where(date => date.DayOfWeek is not DayOfWeek.Friday and not DayOfWeek.Saturday)
                    .ToArray();
                var lastColumn = dates.Length + 2;
                var headerRow = 3;
                var lastRow = headerRow + data.ChildNames.Count;

                worksheet.Cell(1, 1).Value = $"كشف حضور فصل {data.ClassroomName}";
                worksheet.Range(1, 1, 1, lastColumn).Merge();
                worksheet.Cell(1, 1).Style.Font.Bold = true;
                worksheet.Cell(1, 1).Style.Font.FontSize = 16;
                worksheet.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Cell(2, 1).Value = $"{ArabicMonthName(data.StartDate.Month)} {data.StartDate.Year}";
                worksheet.Range(2, 1, 2, lastColumn).Merge();
                worksheet.Cell(2, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Cell(2, 1).Style.Font.Bold = true;
                worksheet.Cell(2, 1).Style.Font.FontSize = 13;

                worksheet.Cell(headerRow, 1).Value = "م";
                worksheet.Cell(headerRow, 2).Value = "اسم الطفل";
                for (var index = 0; index < dates.Length; index++)
                {
                    var cell = worksheet.Cell(headerRow, index + 3);
                    cell.Value = $"{dates[index]:dd/MM}\n{dates[index].ToString("ddd", CultureInfo.GetCultureInfo("en-US"))}";
                    cell.Style.Alignment.WrapText = true;
                }

                var heading = worksheet.Range(headerRow, 1, headerRow, lastColumn);
                heading.Style.Font.Bold = true;
                heading.Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF2E4");
                heading.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                heading.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                heading.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                heading.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                worksheet.Row(headerRow).Height = 38;

                for (var index = 0; index < data.ChildNames.Count; index++)
                {
                    var row = headerRow + index + 1;
                    worksheet.Cell(row, 1).Value = index + 1;
                    worksheet.Cell(row, 2).Value = data.ChildNames[index];
                    worksheet.Row(row).Height = 19;
                }

                var table = worksheet.Range(headerRow, 1, lastRow, lastColumn);
                table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                table.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                if (data.ChildNames.Count > 0)
                {
                    worksheet.Range(headerRow + 1, 1, lastRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Range(headerRow + 1, 2, lastRow, lastColumn).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Range(headerRow + 1, 2, lastRow, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }

                worksheet.Column(1).Width = 4.5;
                worksheet.Column(2).Width = 25;
                for (var column = 3; column <= lastColumn; column++) worksheet.Column(column).Width = 6.2;
                worksheet.SheetView.FreezeRows(headerRow);
                worksheet.SheetView.FreezeColumns(2);
                worksheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
                worksheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
                worksheet.PageSetup.PagesWide = 0;
                worksheet.PageSetup.PagesTall = 0;
                worksheet.PageSetup.Margins.Left = 0.2;
                worksheet.PageSetup.Margins.Right = 0.2;
                worksheet.PageSetup.Margins.Top = 0.35;
                worksheet.PageSetup.Margins.Bottom = 0.35;
                worksheet.PageSetup.CenterHorizontally = true;
                worksheet.PageSetup.PrintAreas.Add($"A1:{worksheet.Cell(lastRow, lastColumn).Address.ColumnLetter}{lastRow}");
                workbook.SaveAs(filePath);
            }, cancellationToken);
            Log.ForContext<ExcelExportService>().Information("Attendance sheet export completed; operation={Operation}; durationMs={DurationMs}; targetFolder={TargetFolder}",
                "ExportAttendanceSheet", timer.ElapsedMilliseconds, targetFolder);
            return Result.Success("تم حفظ ملف Excel بنجاح.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            var kind = exception is IOException io && (io.HResult & 0xFFFF) is 32 or 33 ? "in-use"
                : exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException ? "not-writable" : "unknown";
            Log.ForContext<ExcelExportService>().Warning("Attendance sheet export failed; operation={Operation}; failureKind={FailureKind}; durationMs={DurationMs}; targetFolder={TargetFolder}",
                "ExportAttendanceSheet", kind, timer.ElapsedMilliseconds, targetFolder);
            return exception is IOException && kind == "in-use" ? FileErrors.FileInUse
                : kind == "not-writable" ? FileErrors.NotWritable
                : CommonErrors.InvalidRequest;
        }
    }

    private static string ArabicMonthName(int month) => month switch
    {
        1 => "يناير", 2 => "فبراير", 3 => "مارس", 4 => "أبريل",
        5 => "مايو", 6 => "يونيو", 7 => "يوليو", 8 => "أغسطس",
        9 => "سبتمبر", 10 => "أكتوبر", 11 => "نوفمبر", 12 => "ديسمبر",
        _ => string.Empty
    };

    public async Task<Result> ExportAsync(ExcelExportData data, string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (data.Headers.Count == 0) return CommonErrors.InvalidRequest;

        var targetFolder = Path.GetDirectoryName(filePath) ?? string.Empty;
        var timer = Stopwatch.StartNew();
        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();
                var worksheet = workbook.Worksheets.Add(SanitizeWorksheetName(data.WorksheetName));
                worksheet.RightToLeft = true;

            var hasTitle = !string.IsNullOrWhiteSpace(data.Title);
            var hasFilters = !string.IsNullOrWhiteSpace(data.FilterDescription);
            var headerRow = 1;
            if (hasTitle) { worksheet.Cell(1, 1).Value = data.Title; worksheet.Cell(1, 1).Style.Font.Bold = true; worksheet.Cell(1, 1).Style.Font.FontSize = 16; worksheet.Range(1, 1, 1, data.Headers.Count).Merge(); headerRow++; }
            if (hasFilters) { worksheet.Cell(headerRow, 1).Value = $"الفلاتر المستخدمة: {data.FilterDescription}"; worksheet.Range(headerRow, 1, headerRow, data.Headers.Count).Merge(); worksheet.Cell(headerRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right; headerRow++; }
            for (var column = 0; column < data.Headers.Count; column++)
            {
                var header = worksheet.Cell(headerRow, column + 1);
                header.Value = data.Headers[column];
                header.Style.Font.Bold = true;
                header.Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF2E4");
                header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }

            for (var row = 0; row < data.Rows.Count; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var column = 0; column < data.Headers.Count; column++)
                {
                    var value = column < data.Rows[row].Count ? data.Rows[row][column] : null;
                    worksheet.Cell(row + headerRow + 1, column + 1).Value = value ?? string.Empty;
                }
            }

            worksheet.SheetView.FreezeRows(headerRow);
            if (data.Rows.Count > 0)
                worksheet.Range(headerRow, 1, data.Rows.Count + headerRow, data.Headers.Count).SetAutoFilter();
            worksheet.Columns(1, data.Headers.Count).AdjustToContents(10, 50);
                workbook.SaveAs(filePath);
            }, cancellationToken);
            Log.ForContext<ExcelExportService>().Information("Excel export completed; operation={Operation}; durationMs={DurationMs}; targetFolder={TargetFolder}",
                "ExportExcel", timer.ElapsedMilliseconds, targetFolder);
            return Result.Success("تم حفظ ملف Excel بنجاح.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            var kind = exception is IOException io && (io.HResult & 0xFFFF) is 32 or 33 ? "in-use"
                : exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException ? "not-writable" : "unknown";
            Log.ForContext<ExcelExportService>().Warning("Excel export failed; operation={Operation}; failureKind={FailureKind}; durationMs={DurationMs}; targetFolder={TargetFolder}",
                "ExportExcel", kind, timer.ElapsedMilliseconds, targetFolder);
            return exception is IOException && kind == "in-use" ? FileErrors.FileInUse
                : kind == "not-writable" ? FileErrors.NotWritable
                : CommonErrors.InvalidRequest;
        }
    }

    private static string SanitizeWorksheetName(string name)
    {
        var cleaned = string.IsNullOrWhiteSpace(name) ? "البيانات" : name;
        foreach (var invalid in new[] { ':', '\\', '/', '?', '*', '[', ']' })
            cleaned = cleaned.Replace(invalid, ' ');
        cleaned = cleaned.Trim().Trim('\'');
        if (cleaned.Length > 31) cleaned = cleaned[..31];
        return string.IsNullOrWhiteSpace(cleaned) ? "البيانات" : cleaned;
    }
}
