using System.Drawing;
using ElMomenNursery.Application.Abstractions.Persistence;
using ElMomenNursery.Application.IServices;
using ElMomenNursery.Domain.Entities;
using ElMomenNursery.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace ElMomenNursery.Forms;

internal enum ChildRowHighlight { None, Interrupted, Pending, PartiallyPaid, Paid, Cancelled, Waived }

internal static class RowHighlightPalette
{
    internal const string InterruptedKey = "Display.RowColor.Interrupted";
    internal const string PendingKey = "Display.RowColor.Pending";
    internal const string PartialKey = "Display.RowColor.PartiallyPaid";
    internal const string PaidKey = "Display.RowColor.Paid";
    internal const string CancelledKey = "Display.RowColor.Cancelled";
    internal const string WaivedKey = "Display.RowColor.Waived";
    internal const string LowStockKey = "Display.RowColor.LowStock";

    private static readonly Dictionary<string, Color> Defaults = new()
    {
        [InterruptedKey] = Color.FromArgb(255, 232, 226),
        [PendingKey] = Color.FromArgb(255, 243, 205),
        [PartialKey] = Color.FromArgb(255, 249, 220),
        [PaidKey] = Color.FromArgb(226, 244, 232),
        [CancelledKey] = Color.FromArgb(238, 238, 238),
        [WaivedKey] = Color.FromArgb(229, 239, 250),
        [LowStockKey] = Color.FromArgb(255, 235, 224)
    };
    private static readonly Dictionary<string, Color> Colors = new(Defaults);

    internal static Color Get(string key) => Colors.GetValueOrDefault(key, Color.White);
    internal static Color For(ChildRowHighlight highlight) => highlight switch
    {
        ChildRowHighlight.Interrupted => Get(InterruptedKey), ChildRowHighlight.Pending => Get(PendingKey),
        ChildRowHighlight.PartiallyPaid => Get(PartialKey), ChildRowHighlight.Paid => Get(PaidKey),
        ChildRowHighlight.Cancelled => Get(CancelledKey), ChildRowHighlight.Waived => Get(WaivedKey), _ => Color.White
    };
    internal static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    internal static Color Parse(string? value, string key) => ColorTranslator.FromHtml(
        !string.IsNullOrWhiteSpace(value) && value.Length == 7 && value[0] == '#' ? value : ToHex(Defaults[key]));

    internal static async Task LoadAsync(IServiceProvider services)
    {
        var settings = await services.GetRequiredService<IUnitOfWork>().Repository<AppSetting>()
            .ListAsync(x => x.Key.StartsWith("Display.RowColor."));
        foreach (var key in Defaults.Keys)
            Colors[key] = Parse(settings.FirstOrDefault(x => x.Key == key)?.Value, key);
    }

    internal static async Task SaveAsync(IServiceProvider services, IReadOnlyDictionary<string, Color> values)
    {
        var repo = services.GetRequiredService<IUnitOfWork>().Repository<AppSetting>();
        foreach (var pair in values)
        {
            var setting = await repo.FirstOrDefaultAsync(x => x.Key == pair.Key, asNoTracking: false);
            if (setting is null)
                await repo.AddAsync(new AppSetting { Key = pair.Key, Value = ToHex(pair.Value), Description = "لون تمييز صفوف الحالة." });
            else setting.Value = ToHex(pair.Value);
            Colors[pair.Key] = pair.Value;
        }
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
    }

    internal static ChildRowHighlight FromStatus(SubscriptionStatus status) => status switch
    {
        SubscriptionStatus.Pending => ChildRowHighlight.Pending,
        SubscriptionStatus.PartiallyPaid => ChildRowHighlight.PartiallyPaid,
        SubscriptionStatus.Paid => ChildRowHighlight.Paid,
        SubscriptionStatus.Cancelled => ChildRowHighlight.Cancelled,
        SubscriptionStatus.Waived => ChildRowHighlight.Waived,
        _ => ChildRowHighlight.None
    };

    internal static async Task<Dictionary<Guid, ChildRowHighlight>> LoadChildrenAsync(IServiceProvider services)
    {
        await LoadAsync(services);
        var subscriptions = await services.GetRequiredService<ISubscriptionService>().GetSubscriptionsAsync(new());
        var interrupted = await services.GetRequiredService<IChildAttendanceService>().CheckAbsenceForFifteenDays();
        var highlights = new Dictionary<Guid, ChildRowHighlight>();
        if (subscriptions.IsSuccess)
            foreach (var row in subscriptions.Value.OrderBy(x => x.PeriodStart))
                highlights[row.ChildId] = FromStatus(row.Status);
        if (interrupted.IsSuccess)
            foreach (var row in interrupted.Value) highlights[row.ChildId] = ChildRowHighlight.Interrupted;
        return highlights;
    }
}
