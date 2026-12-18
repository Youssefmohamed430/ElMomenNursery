namespace ElMomenNursery.Application.Services;

public sealed class SubscriptionService : ISubscriptionService
{
    private readonly IUnitOfWork unitOfWork;
    private readonly ILogger<SubscriptionService> logger;
    private readonly IPermissionService permissions;
    private readonly ISessionManager sessions;

    public SubscriptionService(IUnitOfWork unitOfWork, ILogger<SubscriptionService> logger,
        IPermissionService permissions, ISessionManager sessions)
    {
        this.unitOfWork = unitOfWork;
        this.logger = logger;
        this.permissions = permissions;
        this.sessions = sessions;
    }

    public async Task<Result<IReadOnlyList<SubscriptionDto>>> GetSubscriptionsAsync(SubscriptionFilter filter, CancellationToken ct = default)
    {
        if (!permissions.HasAnyPermission("Subscriptions.View", "Payments.View")) return SubscriptionErrors.PermissionDenied;
        IQueryable<Subscription> q = unitOfWork.Repository<Subscription>().Query().Include(x => x.Child);
        if (filter.ClassroomId is Guid classroomId)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            q = q.Where(x => x.Child.ClassEnrollments.Any(enrollment => enrollment.ClassroomId == classroomId &&
                enrollment.StartDate <= today && (enrollment.EndDate == null || enrollment.EndDate >= today)));
        }
        if (filter.Status is not null) q = q.Where(x => x.Status == filter.Status);
        if (filter.PeriodFrom is DateOnly from) q = q.Where(x => x.PeriodEnd >= from);
        if (filter.PeriodTo is DateOnly to) q = q.Where(x => x.PeriodStart <= to);
        var rows = await q.ToListAsync(ct);
        var text = ArabicNameNormalizer.Normalize(filter.SearchText);
        if (text.Length > 0)
            rows = rows.Where(x => ArabicNameNormalizer.Normalize(x.Child.FullName).Contains(text, StringComparison.Ordinal)).ToList();
        var ids = rows.Select(x => x.Id).ToArray();
        var allocations = await unitOfWork.Repository<PaymentAllocation>().Query()
            .Where(x => ids.Contains(x.SubscriptionId) && x.Payment.Status == PaymentStatus.Posted)
            .Select(x => new { x.SubscriptionId, x.AmountApplied, x.Payment.PaidAt }).ToListAsync(ct);
        var paid = allocations.GroupBy(x => x.SubscriptionId).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountApplied));
        var latestPaymentDates = allocations.GroupBy(x => x.SubscriptionId)
            .ToDictionary(g => g.Key, g => (DateOnly?)DateOnly.FromDateTime(g.Max(x => x.PaidAt).LocalDateTime));
        var result = rows.Select(x => ToDto(x, paid.GetValueOrDefault(x.Id), latestPaymentDates.GetValueOrDefault(x.Id)))
            .Where(x => !filter.OnlyWithBalance || x.RemainingAmount > 0)
            .OrderBy(x => x.PeriodStart).ThenBy(x => x.ChildName, StringComparer.CurrentCulture).ToArray();
        return Result.Success<IReadOnlyList<SubscriptionDto>>(result);
    }

    public async Task<Result<IReadOnlyList<ClassroomFilterOptionDto>>> GetClassroomsForFilterAsync(CancellationToken cancellationToken = default)
    {
        if (!permissions.HasAnyPermission("Subscriptions.View", "Payments.View")) return SubscriptionErrors.PermissionDenied;
        var rows = await unitOfWork.Repository<Classroom>().Query()
            .Where(x => x.IsActive).OrderBy(x => x.Name)
            .Select(x => new ClassroomFilterOptionDto(x.Id, x.Name)).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ClassroomFilterOptionDto>>(rows);
    }

    public async Task<Result<SubscriptionDto>> GetSubscriptionByIdAsync(Guid id, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.View")) return SubscriptionErrors.PermissionDenied;
        var item = await GetTrackedSubscription(id, false, ct);
        if (item is null) return SubscriptionErrors.NotFound;
        var allocations = await unitOfWork.Repository<PaymentAllocation>().Query()
            .Where(x => x.SubscriptionId == id && x.Payment.Status == PaymentStatus.Posted)
            .Select(x => new { x.AmountApplied, x.Payment.PaidAt }).ToListAsync(ct);
        DateOnly? latestPaymentDate = allocations.Count == 0 ? null : DateOnly.FromDateTime(allocations.Max(x => x.PaidAt).LocalDateTime);
        return ToDto(item, allocations.Sum(x => x.AmountApplied), latestPaymentDate);
    }

    public async Task<Result<IReadOnlyList<SubscriptionDto>>> GetSubscriptionsForChildAsync(Guid childId, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.View")) return SubscriptionErrors.PermissionDenied;
        var rows = await unitOfWork.Repository<Subscription>().Query().Include(x => x.Child).Where(x => x.ChildId == childId).ToListAsync(ct);
        var payments = await unitOfWork.Repository<PaymentAllocation>().Query().Where(x => rows.Select(s => s.Id).Contains(x.SubscriptionId) && x.Payment.Status == PaymentStatus.Posted)
            .Select(x => new { x.SubscriptionId, x.AmountApplied, x.Payment.PaidAt }).ToListAsync(ct);
        var paid = payments.GroupBy(x => x.SubscriptionId).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountApplied));
        var latestPaymentDates = payments.GroupBy(x => x.SubscriptionId)
            .ToDictionary(g => g.Key, g => (DateOnly?)DateOnly.FromDateTime(g.Max(x => x.PaidAt).LocalDateTime));
        return Result.Success<IReadOnlyList<SubscriptionDto>>(rows.Select(x => ToDto(x, paid.GetValueOrDefault(x.Id), latestPaymentDates.GetValueOrDefault(x.Id))).ToArray());
    }

    public async Task<Result<IReadOnlyList<ChildLookupDto>>> GetChildLookupAsync(string? search, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.View")) return SubscriptionErrors.PermissionDenied;
        var children = await unitOfWork.Repository<Child>().Query().OrderBy(x => x.FullName).ToListAsync(ct);
        var normalizedSearch = ArabicNameNormalizer.Normalize(search);
        var rows = children
            .Where(x => normalizedSearch.Length == 0 || ArabicNameNormalizer.Normalize(x.FullName).Contains(normalizedSearch, StringComparison.Ordinal))
            .Take(100)
            .Select(x => new ChildLookupDto(x.Id, x.FullName)).ToList();
        return Result.Success<IReadOnlyList<ChildLookupDto>>(rows);
    }

    public async Task<Result<IReadOnlyList<ChildSubscriptionStatusDto>>> GetLatestSubscriptionStatusesAsync(CancellationToken ct = default)
    {
        var rows = await unitOfWork.Repository<Subscription>().Query()
            .OrderBy(x => x.PeriodStart)
            .Select(x => new ChildSubscriptionStatusDto(x.ChildId, x.PeriodStart, x.Status))
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<ChildSubscriptionStatusDto>>(rows);
    }

    public async Task<Result<SubscriptionDto>> CreateSubscriptionAsync(CreateSubscriptionDto dto, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.Manage")) return SubscriptionErrors.PermissionDenied;

        if (dto.InitialPayment is not null && !Allowed("Payments.Create")) return SubscriptionErrors.PermissionDenied;

        if (dto.PeriodStart == default || dto.PeriodEnd < dto.PeriodStart) return SubscriptionErrors.InvalidPeriod;

        if (dto.StatusOverride is not null and not (SubscriptionStatus.Cancelled or SubscriptionStatus.Waived))
            return SubscriptionErrors.InvalidStatusTransition;

        var child = await unitOfWork.Repository<Child>().FirstOrDefaultAsync(x => x.Id == dto.ChildId, asNoTracking: false, includeProperties: ["Attendances"] ,cancellationToken: ct);

        if (child is null) return SubscriptionErrors.ChildNotFound;

        var lastAttendance = child.Attendances.OrderByDescending(x => x.AttendanceDate).FirstOrDefault();

        if(lastAttendance is not null && dto.PeriodStart.DayNumber - lastAttendance.AttendanceDate.DayNumber > 15) return AttendanceErrors.AttendanceCountExceeded;

        var amount = dto.StatusOverride == SubscriptionStatus.Waived ? 0m : dto.AmountDue ?? 0m;
        if (amount < 0) return SubscriptionErrors.InvalidAmount;
        if (dto.StatusOverride is SubscriptionStatus.Cancelled or SubscriptionStatus.Waived && dto.InitialPayment is not null) return SubscriptionErrors.PaymentNotAllowedForStatus;

        if (dto.InitialPayment is not null && (dto.InitialPayment.Amount <= 0 || dto.InitialPayment.Amount > amount))
            return dto.InitialPayment.Amount <= 0 ? SubscriptionErrors.InvalidAmount : SubscriptionErrors.OverpaymentNotAllowed;

        var overlap = await unitOfWork.Repository<Subscription>().AnyAsync(x => x.ChildId == child.Id && x.Status != SubscriptionStatus.Cancelled
            && x.PeriodStart <= dto.PeriodEnd && x.PeriodEnd >= dto.PeriodStart, ct);

        if (overlap && !dto.ConfirmOverlappingPeriod) return SubscriptionErrors.OverlappingPeriod;
        var initialPaid = dto.InitialPayment?.Amount ?? 0;

        var sub = new Subscription { ChildId = child.Id, Child = child, PeriodStart = dto.PeriodStart, PeriodEnd = dto.PeriodEnd, AmountDue = amount, Notes = Clean(dto.Notes), Status = dto.StatusOverride is SubscriptionStatus.Cancelled or SubscriptionStatus.Waived ? dto.StatusOverride.Value : ComputeStatus(amount, initialPaid) };

        var before = "—";
        Payment? initialPayment = null;
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await unitOfWork.Repository<Subscription>().AddAsync(sub, ct);
            if (dto.InitialPayment is not null)
            {
                initialPayment = await CreatePayment(sub, dto.InitialPayment.Amount, dto.InitialPayment.PaymentMethod, dto.InitialPayment.Reference, dto.InitialPayment.Notes, dto.InitialPayment.PaymentDate, ct);
                await Audit("Payment.Recorded", initialPayment.Id, "مدفوع سابقًا: 0", SubscriptionValues(sub, dto.InitialPayment.Amount), null, ct, nameof(Payment));
            }
            await Audit("Subscription.Created", sub.Id, before, SubscriptionValues(sub, dto.InitialPayment?.Amount ?? 0), null, ct);
            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw;
        }
        catch (Exception ex)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            logger.LogError(ex, "Subscription creation failed; subscriptionId={SubscriptionId}; childId={ChildId}", sub.Id, child.Id);
            return PersistenceErrorMapper.FromException(ex);
        }

        sub.Child = child;
        var createdDto = ToDto(sub, dto.InitialPayment?.Amount ?? 0,
            initialPayment is null ? null : DateOnly.FromDateTime(initialPayment.PaidAt.LocalDateTime));
        if (initialPayment is not null) createdDto.InitialPaymentReceipt = await WithNurserySettings(ToReceipt(initialPayment, sub, 0, initialPayment.Amount), ct);
        return Result.Success(createdDto, "تم إنشاء الاشتراك.");
    }

    public async Task<Result<SubscriptionDto>> UpdateSubscriptionAsync(Guid id, UpdateSubscriptionDto dto, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.Manage")) return SubscriptionErrors.PermissionDenied;

        if (string.IsNullOrWhiteSpace(dto.Reason)) return SubscriptionErrors.ReasonRequired;

        if (dto.PeriodStart == default || dto.PeriodEnd < dto.PeriodStart || dto.AmountDue < 0) return dto.AmountDue < 0 ? SubscriptionErrors.InvalidAmount : SubscriptionErrors.InvalidPeriod;

        var item = await GetTrackedSubscription(id, true, ct); if (item is null) return SubscriptionErrors.NotFound;

        var paid = await PaidAsync(id, ct);
        var currentStatus = item.Status;
        var targetStatus = dto.StatusOverride;
        if (targetStatus is SubscriptionStatus.Paid or SubscriptionStatus.PartiallyPaid)
            return SubscriptionErrors.InvalidStatusTransition;

        if (targetStatus is SubscriptionStatus.Waived && currentStatus is not (SubscriptionStatus.Pending or SubscriptionStatus.Waived))
            return SubscriptionErrors.InvalidStatusTransition;
        if (targetStatus is SubscriptionStatus.Cancelled && currentStatus is not (SubscriptionStatus.Pending or SubscriptionStatus.Cancelled))
            return SubscriptionErrors.InvalidStatusTransition;
        if (targetStatus is SubscriptionStatus.Pending && currentStatus is not (SubscriptionStatus.Pending or SubscriptionStatus.Cancelled))
            return SubscriptionErrors.InvalidStatusTransition;

        if (currentStatus == SubscriptionStatus.Cancelled && targetStatus == SubscriptionStatus.Pending && paid > 0)
            return SubscriptionErrors.InvalidStatusTransition;

        var requestedAmount = targetStatus == SubscriptionStatus.Waived || currentStatus == SubscriptionStatus.Waived && targetStatus is null
            ? 0m : dto.AmountDue;

        if (requestedAmount < paid) return SubscriptionErrors.AmountBelowPaid;

        var before = SubscriptionValues(item, paid);
        item.PeriodStart = dto.PeriodStart; item.PeriodEnd = dto.PeriodEnd;
        item.AmountDue = requestedAmount; item.Notes = Clean(dto.Notes);

        if (targetStatus is SubscriptionStatus.Cancelled or SubscriptionStatus.Waived) item.Status = targetStatus.Value;
        else if (targetStatus == SubscriptionStatus.Pending) item.Status = SubscriptionStatus.Pending;
        else if (currentStatus is not (SubscriptionStatus.Cancelled or SubscriptionStatus.Waived)) item.Status = ComputeStatus(requestedAmount, paid);

        await Audit("Subscription.Updated", id, before, SubscriptionValues(item, paid), dto.Reason, ct);

        var saveError = await SaveChangesErrorAsync(ct);
        if (saveError is not null) return saveError;
        return Result.Success(ToDto(item, paid), "تم تحديث الاشتراك.");
    }

    public async Task<Result> CancelSubscriptionAsync(Guid id, string reason, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.Manage")) return SubscriptionErrors.PermissionDenied;
        if (string.IsNullOrWhiteSpace(reason)) return SubscriptionErrors.ReasonRequired;
        var item = await GetTrackedSubscription(id, true, ct); if (item is null) return SubscriptionErrors.NotFound;
        if (item.Status == SubscriptionStatus.Cancelled) return SubscriptionErrors.AlreadyCancelled;
        var paid = await PaidAsync(id, ct); var before = SubscriptionValues(item, paid);
        item.Status = SubscriptionStatus.Cancelled;
        await Audit("Subscription.Cancelled", id, before, SubscriptionValues(item, paid), reason, ct);
        var saveError = await SaveChangesErrorAsync(ct);
        if (saveError is not null) return saveError;
        return Result.Success("تم إلغاء الاشتراك.");
    }

    public async Task<Result> DeleteSubscriptionAsync(Guid id, CancellationToken ct = default)
    {
        if (!Allowed("Subscriptions.Manage")) return SubscriptionErrors.PermissionDenied;
        var item = await GetTrackedSubscription(id, true, ct); if (item is null) return SubscriptionErrors.NotFound;

        var allocations = await unitOfWork.Repository<PaymentAllocation>().ListAsync(x => x.SubscriptionId == id, asNoTracking: false, cancellationToken: ct);
        var payments = await unitOfWork.Repository<Payment>().ListAsync(x => x.SubscriptionId == id, asNoTracking: false, cancellationToken: ct);

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            foreach (var allocation in allocations)
                unitOfWork.Repository<PaymentAllocation>().Remove(allocation);

            // Keep the financial record and receipt for audit/history; only detach it from the deleted subscription.
            foreach (var payment in payments)
                payment.SubscriptionId = null;

            await Audit("Subscription.Deleted", id, SubscriptionValues(item, 0), "تم حذف الاشتراك مع الاحتفاظ بسجلات الدفعات", null, ct);
            unitOfWork.Repository<Subscription>().Remove(item);
            await unitOfWork.CommitTransactionAsync(ct);
            return Result.Success("تم حذف الاشتراك وفصل الدفعات المرتبطة به مع الاحتفاظ بسجلاتها المالية.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            logger.LogError(ex, "Subscription deletion failed; subscriptionId={SubscriptionId}", id);
            return PersistenceErrorMapper.FromException(ex);
        }
    }

    public async Task<Result<PaymentReceiptDto>> RecordPaymentAsync(Guid subscriptionId, RecordPaymentDto dto, CancellationToken ct = default)
    {
        if (!Allowed("Payments.Create")) return SubscriptionErrors.PermissionDenied;

        if (dto.Amount <= 0) return SubscriptionErrors.InvalidAmount;

        var item = await GetTrackedSubscription(subscriptionId, true, ct);

        if (item is null) return SubscriptionErrors.NotFound;

        if (item.Status is SubscriptionStatus.Cancelled or SubscriptionStatus.Waived) return SubscriptionErrors.PaymentNotAllowedForStatus;

        var beforePaid = await PaidAsync(subscriptionId, ct);

        if (dto.Amount > item.AmountDue - beforePaid) return SubscriptionErrors.OverpaymentNotAllowed;

        var before = SubscriptionValues(item, beforePaid);

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var payment = await CreatePayment(item, dto.Amount, dto.PaymentMethod, dto.Reference, dto.Notes, dto.PaymentDate, ct);
            var afterPaid = beforePaid + dto.Amount; item.Status = ComputeStatus(item.AmountDue, afterPaid);
            await Audit("Payment.Recorded", payment.Id, before, SubscriptionValues(item, afterPaid), dto.Reason, ct, nameof(Payment));
            await unitOfWork.CommitTransactionAsync(ct);
            return Result.Success(ToReceipt(payment, item, beforePaid, afterPaid), "تم تسجيل الدفعة.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None); throw;
        }
        catch (Exception ex)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            logger.LogError(ex, "Payment recording failed; subscriptionId={SubscriptionId}", subscriptionId);
            return PersistenceErrorMapper.FromException(ex);
        }
    }

    public async Task<Result<PaymentReceiptDto>> GetReceiptAsync(Guid paymentId, CancellationToken ct = default)
    {
        if (!Allowed("Payments.View")) return SubscriptionErrors.PermissionDenied;
        var payment = await unitOfWork.Repository<Payment>().Query().Include(x => x.Child).Include(x => x.Subscription!).Include(x => x.ReceivedByUser).FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (payment?.Subscription is null) return SubscriptionErrors.NotFound;
        var applied = await unitOfWork.Repository<PaymentAllocation>().Query().Where(x => x.SubscriptionId == payment.SubscriptionId && x.Payment.Status == PaymentStatus.Posted)
            .Select(x => new { x.PaymentId, x.AmountApplied, x.Payment.PaidAt }).ToListAsync(ct);
        var paidBefore = applied.Where(x => x.PaidAt < payment.PaidAt || x.PaidAt == payment.PaidAt && x.PaymentId.CompareTo(payment.Id) < 0).Sum(x => x.AmountApplied);
        var paidNow = applied.Where(x => x.PaymentId == paymentId).Sum(x => x.AmountApplied);
        return await WithNurserySettings(ToReceipt(payment, payment.Subscription, paidBefore, paidBefore + paidNow), ct);
    }

    public async Task<Result<IReadOnlyList<PaymentReceiptDto>>> GetPaymentsForSubscriptionAsync(Guid id, CancellationToken ct = default)
    {
        if (!Allowed("Payments.View")) return SubscriptionErrors.PermissionDenied;
        var item = await GetTrackedSubscription(id, false, ct); if (item is null) return SubscriptionErrors.NotFound;
        var payments = await unitOfWork.Repository<Payment>().Query().Include(x => x.Child).Include(x => x.ReceivedByUser).Include(x => x.Allocations)
            .Where(x => x.SubscriptionId == id).OrderByDescending(x => x.PaidAt).ToListAsync(ct);
        decimal paid = 0; var rows = new List<PaymentReceiptDto>();
        foreach (var payment in payments.Where(x => x.Status == PaymentStatus.Posted).OrderBy(x => x.PaidAt))
        { rows.Add(ToReceipt(payment, item, paid, paid + payment.Amount)); paid += payment.Amount; }
        var settings = await unitOfWork.Repository<AppSetting>().Query().Where(x => x.Key == "Nursery.Name" || x.Key == "Nursery.Address" || x.Key == "Nursery.Phone").ToListAsync(ct);
        return Result.Success<IReadOnlyList<PaymentReceiptDto>>(rows.OrderByDescending(x => x.PaidAt).Select(x => WithNurserySettings(x, settings)).ToArray());
    }

    private bool Allowed(string code) => PermissionGuard.Check(permissions, code) is null;
    private async Task<Error?> SaveChangesErrorAsync(CancellationToken ct)
    {
        try { await unitOfWork.SaveChangesAsync(ct); return null; }
        catch (DbUpdateException exception)
        {
            var error = PersistenceErrorMapper.FromException(exception);
            logger.LogWarning(exception, "Subscription operation failed during persistence; errorCode={ErrorCode}", error.Code);
            return error;
        }
    }
    private Task<Subscription?> GetTrackedSubscription(Guid id, bool tracked, CancellationToken ct) => unitOfWork.Repository<Subscription>().FirstOrDefaultAsync(x => x.Id == id, asNoTracking: !tracked,
        includeProperties: [nameof(Subscription.Child)], cancellationToken: ct);
    private async Task<decimal> PaidAsync(Guid id, CancellationToken ct) => (await unitOfWork.Repository<PaymentAllocation>().Query().Where(x => x.SubscriptionId == id && x.Payment.Status == PaymentStatus.Posted).Select(x => x.AmountApplied).ToListAsync(ct)).Sum();

    private async Task<Payment> CreatePayment(Subscription sub, decimal amount, PaymentMethod method, string? reference, string? notes, DateOnly? paymentDate, CancellationToken ct)
    {
        var now = DateTimeOffset.Now; var year = now.Year; var key = $"Receipts.Sequence.{year}";
        var setting = await unitOfWork.Repository<AppSetting>().FirstOrDefaultAsync(x => x.Key == key, asNoTracking: false, cancellationToken: ct);
        var sequence = setting is null ? 1 : int.Parse(setting.Value, System.Globalization.CultureInfo.InvariantCulture) + 1;
        if (setting is null) await unitOfWork.Repository<AppSetting>().AddAsync(new AppSetting { Key = key, Value = sequence.ToString(System.Globalization.CultureInfo.InvariantCulture), Description = "عداد أرقام الإيصالات السنوي." }, ct);
        else setting.Value = sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var paidAt = paymentDate is DateOnly day
            ? new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)))
            : now;
        var payment = new Payment { ChildId = sub.ChildId, Child = sub.Child, SubscriptionId = sub.Id, Subscription = sub, Amount = amount,
            PaidAt = paidAt, PaymentMethod = method, Reference = Clean(reference), Notes = Clean(notes), ReceivedByUserId = sessions.CurrentUser?.UserId,
            ReceiptNumber = $"R-{year}-{sequence:000000}" };
        await unitOfWork.Repository<Payment>().AddAsync(payment, ct);
        var allocation = new PaymentAllocation { Payment = payment, PaymentId = payment.Id, Subscription = sub, SubscriptionId = sub.Id, AmountApplied = amount };
        await unitOfWork.Repository<PaymentAllocation>().AddAsync(allocation, ct);
        return payment;
    }

    private async Task Audit(string action, Guid id, string before, string after, string? reason, CancellationToken ct, string entityType = nameof(Subscription))
    {
        await unitOfWork.Repository<AuditLog>().AddAsync(new AuditLog { Action = action, EntityType = entityType, EntityId = id.ToString("D"),
            UserAccountId = sessions.CurrentUser?.UserId, ChangeSummary = $"قبل: {before}; بعد: {after}; السبب: {reason ?? "—"}; المستخدم: {sessions.CurrentUser?.FullName ?? "—"}" }, ct);
    }

    private async Task<PaymentReceiptDto> WithNurserySettings(PaymentReceiptDto receipt, CancellationToken ct)
    {
        var settings = await unitOfWork.Repository<AppSetting>().Query().Where(x => x.Key == "Nursery.Name" || x.Key == "Nursery.Address" || x.Key == "Nursery.Phone").ToListAsync(ct);
        return WithNurserySettings(receipt, settings);
    }
    private static PaymentReceiptDto WithNurserySettings(PaymentReceiptDto receipt, IReadOnlyCollection<AppSetting> settings) => receipt with
    { NurseryName = GetNurseryName(settings),
      NurseryAddress = settings.FirstOrDefault(x => x.Key == "Nursery.Address")?.Value,
      NurseryPhone = settings.FirstOrDefault(x => x.Key == "Nursery.Phone")?.Value };

    private static string GetNurseryName(IReadOnlyCollection<AppSetting> settings)
    {
        var configuredName = settings.FirstOrDefault(x => x.Key == "Nursery.Name")?.Value;
        return string.IsNullOrWhiteSpace(configuredName) || configuredName is "حضانة المؤمن" or "حضانة المؤمن الصغير"
            ? "حضانة دار المؤمن الصغير" : configuredName;
    }

    private static string SubscriptionValues(Subscription s, decimal paid) => $"childId={s.ChildId};period={s.PeriodStart:yyyy-MM-dd}..{s.PeriodEnd:yyyy-MM-dd};due={s.AmountDue};paid={paid};status={s.Status}";
    private static SubscriptionDto ToDto(Subscription s, decimal paid, DateOnly? lastPaymentDate = null) => new() { Id = s.Id, ChildId = s.ChildId, ChildName = s.Child.FullName,
        PeriodStart = s.PeriodStart, PeriodEnd = s.PeriodEnd,
        AmountDue = s.AmountDue, PaidAmount = paid, LastPaymentDate = lastPaymentDate, RemainingAmount = Math.Max(0, s.AmountDue - paid), Status = s.Status, Notes = s.Notes, CreatedAt = s.CreatedAt };
    private PaymentReceiptDto ToReceipt(Payment p, Subscription s, decimal paidBefore, decimal paidAfter) => new(p.Id, p.ReceiptNumber ?? string.Empty,
        p.PaidAt, p.Child.FullName, s.PeriodStart, s.PeriodEnd, s.AmountDue, paidBefore, p.Amount,
        Math.Max(0, s.AmountDue - paidAfter), p.PaymentMethod, p.Reference, p.ReceivedByUser?.FullName ?? (p.ReceivedByUserId == sessions.CurrentUser?.UserId ? sessions.CurrentUser?.FullName : "—") ?? "—", p.Notes);
    public static SubscriptionStatus ComputeStatus(decimal due, decimal paid) => SubscriptionRules.ComputeStatus(due, paid);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public async Task<Result<IReadOnlyList<SubscriptionDto>>> CreateSubscriptionsAsyncAtTheFirstOfMonth(CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var periodStart = new DateOnly(today.Year, today.Month, 1);
        var periodEnd = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));

        var children = await unitOfWork.Repository<Child>().Query()
            .Where(x => !x.IsDeleted && x.EnrollmentDate <= periodEnd)
            .ToListAsync(cancellationToken);

        var childIds = children.Select(x => x.Id).ToArray();
        var existing = await unitOfWork.Repository<Subscription>().Query()
            .IgnoreQueryFilters()
            .Where(x => childIds.Contains(x.ChildId) && x.PeriodStart <= periodEnd && x.PeriodEnd >= periodStart)
            .Select(x => x.ChildId).ToListAsync(cancellationToken);
        var existingChildIds = existing.ToHashSet();
        var previousAmounts = await unitOfWork.Repository<Subscription>().Query()
            .Where(x => childIds.Contains(x.ChildId) && x.PeriodStart < periodStart &&
                x.Status != SubscriptionStatus.Cancelled && x.Status != SubscriptionStatus.Waived)
            .OrderByDescending(x => x.PeriodStart)
            .Select(x => new { x.ChildId, x.AmountDue }).ToListAsync(cancellationToken);

        var amountByChild = previousAmounts.GroupBy(x => x.ChildId).ToDictionary(x => x.Key, x => x.First().AmountDue);
        var subscriptions = children.Where(x => !existingChildIds.Contains(x.Id)).Select(child => new Subscription
        {
            ChildId = child.Id, Child = null!, PeriodStart = periodStart, PeriodEnd = periodEnd,
            AmountDue = amountByChild.GetValueOrDefault(child.Id, 450m), Status = SubscriptionStatus.Pending
        }).ToArray();

        if (subscriptions.Length == 0)
            return Result.Success<IReadOnlyList<SubscriptionDto>>([]);

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await unitOfWork.Repository<Subscription>().AddRangeAsync(subscriptions, cancellationToken);
            foreach (var subscription in subscriptions)
                await Audit("Subscription.Created", subscription.Id, "—", SubscriptionValues(subscription, 0), "إنشاء الاشتراك الشهري تلقائيًا", cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            var childrenById = children.ToDictionary(x => x.Id);
            return Result.Success<IReadOnlyList<SubscriptionDto>>(subscriptions.Select(s => new SubscriptionDto
            {
                Id = s.Id, ChildId = s.ChildId, ChildName = childrenById[s.ChildId].FullName,
                PeriodStart = s.PeriodStart, PeriodEnd = s.PeriodEnd, AmountDue = s.AmountDue,
                Status = s.Status, Notes = s.Notes, CreatedAt = s.CreatedAt
            }).ToArray());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            logger.LogError(exception, "Monthly subscription generation failed; periodStart={PeriodStart}; periodEnd={PeriodEnd}", periodStart, periodEnd);
            return PersistenceErrorMapper.FromException(exception);
        }
    }

    public async Task<Result<PaymentReceiptDto>> MarkPaidSubscriptionAsync(Guid id, PaymentMethod method = PaymentMethod.Cash, CancellationToken cancellationToken = default)
    {
        var subscription = await GetSubscriptionByIdAsync(id, cancellationToken);
        if (subscription.IsFailure) return subscription.Error;
        if (subscription.Value.RemainingAmount <= 0) return SubscriptionErrors.OverpaymentNotAllowed;
        return await RecordPaymentAsync(id, new RecordPaymentDto(subscription.Value.RemainingAmount, method), cancellationToken);
    }

    public Task<Result<PaymentReceiptDto>> MarkPaidSubscriptionWithSpecificAmountAsync(Guid id, decimal amount, PaymentMethod method = PaymentMethod.Cash, CancellationToken cancellationToken = default)
    {
        return RecordPaymentAsync(id, new RecordPaymentDto(amount, method), cancellationToken);
    }
}
