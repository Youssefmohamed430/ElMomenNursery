namespace ElMomenNursery.Domain.Abstractions;

public static class InvoiceErrors
{
    public static readonly Error NotFound = new("Invoices.NotFound", "لم يتم العثور على الفاتورة.");
    public static readonly Error AlreadyReturned = new("Invoices.AlreadyReturned", "تمت إعادة هذه الفاتورة بالفعل.");
    public static readonly Error ReturnReasonRequired = new("Invoices.ReturnReasonRequired", "سبب الإعادة مطلوب.");
    public static readonly Error InvalidReturnStatus = new("Invoices.InvalidReturnStatus", "لا يمكن إعادة فاتورة غير مرحّلة.");
    public static readonly Error PermissionDenied = new("Invoices.PermissionDenied", "لا تملك الصلاحية اللازمة لإعادة الفاتورة.");
}
