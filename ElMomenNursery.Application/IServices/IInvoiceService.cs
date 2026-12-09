using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Domain.Abstractions;

namespace ElMomenNursery.Application.IServices;

public interface IInvoiceService
{
    Task<Result<IReadOnlyList<InvoiceListItemDto>>> GetInvoicesAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<InventorySalesSummaryDto>>> GetInventorySalesSummaryAsync(DateOnly start, DateOnly end, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<InventoryItemDto>>> GetAvailableItemsAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<InventoryCategoryLookupDto>>> GetInvoiceCategoriesAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ChildLookupDto>>> GetInvoiceChildrenAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<InventoryItemDto>>> BrowseAvailableItemsAsync(Guid? categoryId, string? searchText, CancellationToken cancellationToken = default);
    Task<Result<InvoiceReceiptDto>> CreateInvoiceAsync(CreateInvoiceDto dto, CancellationToken cancellationToken = default);
    Task<Result> ReturnInvoiceAsync(Guid invoiceId, string reason, CancellationToken cancellationToken = default);
}
