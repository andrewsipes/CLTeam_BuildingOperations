using BuildingOperations.Shared;

namespace BuildingOperations.Modules.Billing.Domain;

public sealed record PaymentInput(Guid IdempotencyKey, decimal Amount,
    DateOnly? PaymentDate = null, string? Method = null, string? Reference = null);

public sealed record PaymentRecord(Guid Id, Guid StatementId, decimal Amount,
    DateOnly? PaymentDate, string? Method, string? Reference);

public static class PaymentRules
{
    public static void Validate(PaymentInput input, bool manager, DateOnly today)
    {
        if (input.Amount != BillingCalculator.Money(input.Amount) || input.IdempotencyKey == Guid.Empty)
            throw new DomainException(400, "invalid_payment", "Use a positive two-decimal amount and a nonempty idempotency key.");
        if (manager && (input.PaymentDate is null || string.IsNullOrWhiteSpace(input.Method) || string.IsNullOrWhiteSpace(input.Reference)))
            throw new DomainException(400, "payment_details_required", "Managers must supply payment date, method and reference.");
        if (!manager && (input.PaymentDate is not null || input.Method is not null || input.Reference is not null))
            throw new DomainException(400, "provider_details_managed", "The simulated provider supplies resident payment details.");
        if (input.PaymentDate > today)
            throw DomainException.Unprocessable("future_payment", "A recorded payment cannot be future dated.");
    }

    public static void RequireMatchingRetry(PaymentRecord existing, Guid statementId, PaymentInput input, bool manager)
    {
        if (existing.Amount != input.Amount || existing.StatementId != statementId ||
            manager && (existing.PaymentDate != input.PaymentDate || existing.Method != input.Method!.Trim() ||
                existing.Reference != input.Reference!.Trim()))
            throw DomainException.Conflict("payment_retry_mismatch", "The idempotency key belongs to a different payment.");
    }

    public static void RequireBalance(decimal amount, decimal paid, decimal adjustedTotal)
    {
        if (paid + amount > adjustedTotal)
            throw DomainException.Conflict("overpayment", "The payment exceeds the outstanding balance.");
    }
}
