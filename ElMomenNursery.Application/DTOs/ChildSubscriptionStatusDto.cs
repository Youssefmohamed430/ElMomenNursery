using ElMomenNursery.Domain.Enums;

namespace ElMomenNursery.Application.DTOs;

public sealed record ChildSubscriptionStatusDto(Guid ChildId, DateOnly PeriodStart, SubscriptionStatus Status);
