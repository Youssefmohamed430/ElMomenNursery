namespace ElMomenNursery.Application.Services;

public sealed class InvoiceService(IUnitOfWork uow, ILogger<InvoiceService> logger, IPermissionService permissions, ISessionManager sessions) : IInvoiceService
{
    public async Task<Result<IReadOnlyList<InvoiceListItemDto>>> GetInvoicesAsync(CancellationToken ct = default)
    {
        if (!permissions.HasAnyPermission("Payments.View", "Inventory.Manage", "Finance.ManageIncome")) return CommonErrors.PermissionDenied;
        var rows = await uow.Repository<Invoice>().Query().Include(x => x.Child).Include(x => x.Lines)
            .OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        return Result.Success<IReadOnlyList<InvoiceListItemDto>>(rows.Select(x => new InvoiceListItemDto(
            x.Id, x.InvoiceNumber, x.InvoiceDate, x.CustomerName ?? x.Child?.FullName ?? "عميل نقدي", x.TotalAmount,
            x.Status, x.PaymentMethod, x.PaymentReference,
            x.Lines.Select(line => new InvoiceReceiptLineDto(line.ItemNameSnapshot, line.UnitPriceSnapshot, line.Quantity, line.LineTotal)).ToArray())).ToArray());
    }

    public async Task<Result<IReadOnlyList<InventorySalesSummaryDto>>> GetInventorySalesSummaryAsync(DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        if (!Allowed("Inventory.Export")) return InventoryErrors.PermissionDenied;
        if (start == default || end < start) return new Error("Invoices.InvalidDateRange", "حدد فترة تاريخ صحيحة.");
        var lines = await uow.Repository<InvoiceLine>().Query()
            .Where(x => x.InventoryItemId != null && x.Invoice.Status == InvoiceStatus.Posted
                && x.Invoice.InvoiceDate >= start && x.Invoice.InvoiceDate <= end)
            .Select(x => new { ItemId = x.InventoryItemId!.Value, x.ItemNameSnapshot, x.Quantity, x.LineTotal, x.Invoice.InvoiceDate })
            .ToListAsync(ct);
        IReadOnlyList<InventorySalesSummaryDto> rows = lines.GroupBy(x => x.ItemId).Select(group =>
        {
            var name = group.OrderByDescending(x => x.InvoiceDate).ThenBy(x => x.ItemNameSnapshot, StringComparer.CurrentCulture).First().ItemNameSnapshot;
            return new InventorySalesSummaryDto(group.Key, name, group.Sum(x => x.Quantity), group.Sum(x => x.LineTotal));
        }).OrderBy(x => x.ItemName, StringComparer.CurrentCulture).ToArray();
        return Result.Success(rows);
    }

    private bool Allowed(string permission) => PermissionGuard.Check(permissions, permission) is null;

    public async Task<Result> ReturnInvoiceAsync(Guid invoiceId, string reason, CancellationToken ct = default)
    {
        if (!permissions.HasAnyPermission("Finance.ManageIncome", "Inventory.Manage", "Payments.Edit")) return InvoiceErrors.PermissionDenied;
        if (string.IsNullOrWhiteSpace(reason)) return InvoiceErrors.ReturnReasonRequired;
        var invoice = await uow.Repository<Invoice>().Query(asNoTracking: false).Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null) return InvoiceErrors.NotFound;
        if (invoice.Status == InvoiceStatus.Voided) return InvoiceErrors.AlreadyReturned;
        if (invoice.Status != InvoiceStatus.Posted) return InvoiceErrors.InvalidReturnStatus;

        var itemIds = invoice.Lines.Where(x => x.InventoryItemId.HasValue).Select(x => x.InventoryItemId!.Value).Distinct().ToArray();
        var items = await uow.Repository<InventoryItem>().Query(asNoTracking: false).IgnoreQueryFilters()
            .Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var now = DateTimeOffset.UtcNow;
        await uow.BeginTransactionAsync(ct);
        try
        {
            foreach (var line in invoice.Lines.Where(x => x.InventoryItemId.HasValue))
            {
                if (!items.TryGetValue(line.InventoryItemId!.Value, out var item))
                    throw new InvalidOperationException($"Inventory item for invoice line {line.Id} is missing.");
                item.Quantity = checked(item.Quantity + line.Quantity);
                await uow.Repository<StockMovement>().AddAsync(new StockMovement
                {
                    InventoryItemId = item.Id, InventoryItem = item, Quantity = line.Quantity,
                    MovementType = StockMovementType.Return, OccurredAt = now, InvoiceLineId = line.Id,
                    InvoiceLine = line, RecordedByUserId = sessions.CurrentUser?.UserId,
                    Notes = $"إعادة فاتورة {invoice.InvoiceNumber}: {reason.Trim()}"
                }, ct);
            }
            invoice.Status = InvoiceStatus.Voided;
            invoice.UpdatedAt = now;
            await uow.Repository<AuditLog>().AddAsync(new AuditLog
            {
                Action = "Invoice.Returned", EntityType = nameof(Invoice), EntityId = invoice.Id.ToString("D"),
                UserAccountId = sessions.CurrentUser?.UserId,
                ChangeSummary = $"invoice={invoice.InvoiceNumber};date={invoice.InvoiceDate:yyyy-MM-dd};total={invoice.TotalAmount:N2};reason={reason.Trim()}"
            }, ct);
            await uow.CommitTransactionAsync(ct);
            return Result.Success("تمت إعادة الفاتورة واستعادة الكميات للمخزن.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await uow.RollbackTransactionAsync(CancellationToken.None); throw;
        }
        catch (Exception ex)
        {
            await uow.RollbackTransactionAsync(CancellationToken.None);
            logger.LogError(ex, "Inventory invoice return failed; invoiceId={InvoiceId}", invoiceId);
            return PersistenceErrorMapper.FromException(ex);
        }
    }

    public async Task<Result<IReadOnlyList<InventoryItemDto>>> GetAvailableItemsAsync(CancellationToken ct = default)
    {
        if (!Allowed("Payments.View")) return InventoryErrors.PermissionDenied;
        var rows = await uow.Repository<InventoryItem>().Query().Include(x => x.Category)
            .Where(x => x.IsActive && x.Quantity > 0 && x.Category.IsActive)
            .OrderBy(x => x.Name).ToListAsync(ct);
        return Result.Success<IReadOnlyList<InventoryItemDto>>(rows.Select(x => new InventoryItemDto { Id=x.Id, Name=x.Name, CategoryId=x.CategoryId, CategoryName=x.Category.Name, UnitPrice=x.UnitPrice, Quantity=x.Quantity, IsActive=x.IsActive, CategoryIsActive=x.Category.IsActive }).ToArray());
    }

    public async Task<Result<IReadOnlyList<InventoryCategoryLookupDto>>> GetInvoiceCategoriesAsync(CancellationToken ct = default)
    {
        if (!Allowed("Payments.View")) return InventoryErrors.PermissionDenied;
        var rows = await uow.Repository<InventoryCategory>().Query().Include(x => x.ParentCategory).Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(ct);
        return Result.Success<IReadOnlyList<InventoryCategoryLookupDto>>(rows.Select(x => new InventoryCategoryLookupDto(x.Id, x.Name, x.IsActive, x.ParentCategoryId, x.ParentCategory?.Name)).ToArray());
    }

    public async Task<Result<IReadOnlyList<ChildLookupDto>>> GetInvoiceChildrenAsync(CancellationToken ct = default)
    {
        if (!Allowed("Payments.Create")) return InventoryErrors.PermissionDenied;
        var rows = await uow.Repository<Child>().Query().OrderBy(x => x.FullName).ToListAsync(ct);
        return Result.Success<IReadOnlyList<ChildLookupDto>>(rows.Select(x => new ChildLookupDto(x.Id, x.FullName)).ToArray());
    }

    public async Task<Result<IReadOnlyList<InventoryItemDto>>> BrowseAvailableItemsAsync(Guid? categoryId, string? searchText, CancellationToken ct = default)
    {
        if (!Allowed("Payments.View")) return InventoryErrors.PermissionDenied;
        var query = uow.Repository<InventoryItem>().Query().Include(x => x.Category).Where(x => x.IsActive && x.Category.IsActive);
        if (categoryId is Guid selectedCategory)
        {
            var categories = await uow.Repository<InventoryCategory>().Query().Select(x => new { x.Id, x.ParentCategoryId }).ToListAsync(ct);
            var children = categories.ToLookup(x => x.ParentCategoryId, x => x.Id);
            var ids = new HashSet<Guid>(); var pending = new Stack<Guid>(); pending.Push(selectedCategory);
            while (pending.Count > 0) { var id = pending.Pop(); if (!ids.Add(id)) continue; foreach (var descendant in children[id]) pending.Push(descendant); }
            query = query.Where(x => ids.Contains(x.CategoryId));
        }
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim();
            if (Guid.TryParse(term, out var itemId)) query = query.Where(x => x.Name.Contains(term) || x.Id == itemId);
            else query = query.Where(x => x.Name.Contains(term));
        }
        var rows = await query.OrderBy(x => x.Name).ToListAsync(ct);
        return Result.Success<IReadOnlyList<InventoryItemDto>>(rows.Select(x => new InventoryItemDto
        { Id = x.Id, Name = x.Name, CategoryId = x.CategoryId, CategoryName = x.Category.Name, UnitPrice = x.UnitPrice,
          Quantity = x.Quantity, IsActive = x.IsActive, CategoryIsActive = x.Category.IsActive }).ToArray());
    }

    public async Task<Result<InvoiceReceiptDto>> CreateInvoiceAsync(CreateInvoiceDto dto, CancellationToken ct = default)
    {
        if (!Allowed("Payments.Create")) return CommonErrors.PermissionDenied;
        if (string.IsNullOrWhiteSpace(dto.CustomerName))
            return new Error("Invoices.CustomerRequired", "اسم العميل مطلوب لإصدار الفاتورة.");
        if (dto.Lines.Count == 0 || dto.Lines.Any(x => string.IsNullOrWhiteSpace(x.Description) || x.UnitPrice < 0 || x.Quantity <= 0 || decimal.Round(x.UnitPrice, 2) != x.UnitPrice))
            return new Error("Invoices.InvalidLines", "أضف بندًا واحدًا على الأقل وتأكد من صحة الوصف والسعر والكمية.");
        var child = dto.ChildId is Guid childId ? await uow.Repository<Child>().FirstOrDefaultAsync(x => x.Id == childId, asNoTracking:false, cancellationToken:ct) : null;
        if (dto.ChildId is not null && child is null) return new Error("Invoices.ChildNotFound", "لم يتم العثور على الطفل المحدد.");
        var inventoryIds = dto.Lines.Where(x => x.InventoryItemId.HasValue).Select(x => x.InventoryItemId!.Value).Distinct().ToArray();
        var items = await uow.Repository<InventoryItem>().Query(asNoTracking:false).Include(x => x.Category)
            .Where(x => inventoryIds.Contains(x.Id) && x.IsActive && x.Category.IsActive).ToDictionaryAsync(x => x.Id, ct);
        if (items.Count != inventoryIds.Length)
        {
            logger.LogWarning("Invoice creation rejected; inventory item unavailable; requestedCount={RequestedCount}; availableCount={AvailableCount}", inventoryIds.Length, items.Count);
            return new Error("Invoices.ItemUnavailable", "أحد الأصناف لم يعد متاحًا للبيع.");
        }
        foreach (var group in dto.Lines.Where(x => x.InventoryItemId.HasValue).GroupBy(x => x.InventoryItemId!.Value))
        {
            var item = items[group.Key];
            var requested = group.Sum(x => x.Quantity);
            if (requested > item.Quantity)
            {
                logger.LogWarning("Invoice creation rejected due to insufficient stock; itemId={ItemId}; requestedQuantity={RequestedQuantity}; availableQuantity={AvailableQuantity}", item.Id, requested, item.Quantity);
                return new Error("Invoices.InsufficientStock", $"الكمية المتاحة من «{item.Name}» هي {item.Quantity}.");
            }
        }
        var now = DateTimeOffset.Now;
        var year = now.Year;
        var settingKey = $"Invoices.Sequence.{year}";
        var setting = await uow.Repository<AppSetting>().FirstOrDefaultAsync(x => x.Key == settingKey, asNoTracking:false, cancellationToken:ct);
        var sequence = setting is null ? 1 : int.Parse(setting.Value, System.Globalization.CultureInfo.InvariantCulture) + 1;
        if (setting is null) await uow.Repository<AppSetting>().AddAsync(new AppSetting { Key=settingKey, Value=sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), Description="عداد أرقام الفواتير السنوي." }, ct);
        else setting.Value = sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var invoice = new Invoice { InvoiceNumber=$"I-{year}-{sequence:000000}", InvoiceDate=DateOnly.FromDateTime(now.Date), ChildId=child?.Id, Child=child,
            CustomerName=Clean(dto.CustomerName), CreatedByUserId=sessions.CurrentUser?.UserId, TotalAmount=dto.Lines.Sum(x => x.UnitPrice*x.Quantity), Status=InvoiceStatus.Posted, PaymentMethod=dto.PaymentMethod, PaymentReference=Clean(dto.Reference), Notes=Clean(dto.Notes) };
        foreach (var source in dto.Lines)
        {
            var item = source.InventoryItemId is Guid id ? items[id] : null;
            var line = new InvoiceLine { Invoice=invoice, InvoiceId=invoice.Id, InventoryItemId=item?.Id, InventoryItem=item,
                ItemNameSnapshot=Clean(source.Description)!, UnitPriceSnapshot=source.UnitPrice, Quantity=source.Quantity, LineTotal=source.UnitPrice*source.Quantity };
            invoice.Lines.Add(line);
        }
        await uow.BeginTransactionAsync(ct);
        try
        {
            await uow.Repository<Invoice>().AddAsync(invoice, ct);
            foreach (var line in invoice.Lines.Where(x => x.InventoryItem is not null))
            {
                var item = line.InventoryItem!;
                item.Quantity -= line.Quantity;
                await uow.Repository<StockMovement>().AddAsync(new StockMovement { InventoryItem=item, InventoryItemId=item.Id, Quantity=-line.Quantity, MovementType=StockMovementType.SaleOut, OccurredAt=now, InvoiceLine=line, InvoiceLineId=line.Id, RecordedByUserId=sessions.CurrentUser?.UserId, Notes=$"فاتورة {invoice.InvoiceNumber}" }, ct);
            }
            await uow.Repository<AuditLog>().AddAsync(new AuditLog { Action="Invoice.Created", EntityType=nameof(Invoice), EntityId=invoice.Id.ToString("D"), UserAccountId=sessions.CurrentUser?.UserId, ChangeSummary=$"invoice={invoice.InvoiceNumber};total={invoice.TotalAmount};lines={invoice.Lines.Count}" }, ct);
            await uow.CommitTransactionAsync(ct);
            logger.LogInformation("Invoice created successfully; operation={Operation}; invoiceNumber={InvoiceNumber}; totalAmount={TotalAmount}; lineCount={LineCount}",
                "CreateInvoice", invoice.InvoiceNumber, invoice.TotalAmount, invoice.Lines.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { await uow.RollbackTransactionAsync(CancellationToken.None); throw; }
        catch (Exception ex) { await uow.RollbackTransactionAsync(CancellationToken.None); logger.LogError(ex,"Invoice posting failed; invoiceId={InvoiceId}",invoice.Id); return PersistenceErrorMapper.FromException(ex); }
        var nurserySettings = await uow.Repository<AppSetting>().Query()
            .Where(x => x.Key == "Nursery.Name" || x.Key == "Nursery.Address" || x.Key == "Nursery.Phone")
            .ToListAsync(ct);
        return Result.Success(ToReceipt(invoice, child, now, dto.PaymentMethod, sessions.CurrentUser?.FullName, nurserySettings), "تم حفظ الفاتورة وتحديث كميات المخزن.");
    }

    private static InvoiceReceiptDto ToReceipt(Invoice invoice, Child? child, DateTimeOffset now, PaymentMethod method, string? issuedByName, IReadOnlyCollection<AppSetting> settings) => new(
        invoice.Id, invoice.InvoiceNumber, now, invoice.CustomerName, child?.FullName,
        invoice.Lines.Select(x => new InvoiceReceiptLineDto(x.ItemNameSnapshot, x.UnitPriceSnapshot, x.Quantity, x.LineTotal)).ToArray(),
        invoice.TotalAmount, method, invoice.PaymentReference, issuedByName, invoice.Notes,
        NurseryName(settings),
        settings.FirstOrDefault(x => x.Key == "Nursery.Address")?.Value,
        settings.FirstOrDefault(x => x.Key == "Nursery.Phone")?.Value);

    private static string NurseryName(IReadOnlyCollection<AppSetting> settings)
    {
        var configuredName = settings.FirstOrDefault(x => x.Key == "Nursery.Name")?.Value;
        return string.IsNullOrWhiteSpace(configuredName) || configuredName is "حضانة المؤمن" or "حضانة المؤمن الصغير"
            ? "حضانة دار المؤمن الصغير" : configuredName;
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
