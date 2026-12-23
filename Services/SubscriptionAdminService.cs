using System.Text.Json;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface ISubscriptionAdminService
    {
        Task<IEnumerable<CustomerPickerDto>> GetCustomersAsync(CancellationToken cancellationToken = default);
        Task<CustomerSubscriptionsOverviewDto?> GetCustomerOverviewAsync(int clientId, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> SaveSubscriptionAsync(SaveCustomerSubscriptionRequest request, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> UpdateStatusAsync(int subscriptionId, string status, string? reason, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> RenewAsync(int subscriptionId, DateTime? newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<IEnumerable<SubscriptionAuditItemDto>> GetHistoryAsync(string subscriptionCode, CancellationToken cancellationToken = default);
        Task<CustomerProductMatrixDto> GetMatrixAsync(string? search = null, CancellationToken cancellationToken = default);
    }

    public class SubscriptionAdminService : ISubscriptionAdminService
    {
        private readonly ISubscriptionAdminRepository _repository;
        private readonly IPlatformAuditRepository _auditRepository;

        public SubscriptionAdminService(ISubscriptionAdminRepository repository, IPlatformAuditRepository auditRepository)
        {
            _repository = repository;
            _auditRepository = auditRepository;
        }

        public Task<IEnumerable<CustomerPickerDto>> GetCustomersAsync(CancellationToken cancellationToken = default)
            => _repository.GetCustomersAsync(cancellationToken);

        public async Task<CustomerSubscriptionsOverviewDto?> GetCustomerOverviewAsync(int clientId, CancellationToken cancellationToken = default)
        {
            var customer = await _repository.GetCustomerByIdAsync(clientId, cancellationToken);
            if (customer == null) return null;

            var rows = await _repository.GetCustomerProductRowsAsync(clientId, cancellationToken);

            return new CustomerSubscriptionsOverviewDto
            {
                Customer = customer,
                Rows = rows,
                LiveCount = rows.Count(r => r.IsSubscribed && (r.SubscriptionStatus.Equals("Active", StringComparison.OrdinalIgnoreCase) || r.SubscriptionStatus.Equals("Trial", StringComparison.OrdinalIgnoreCase))),
                PendingCount = rows.Count(r => r.IsSubscribed && r.SubscriptionStatus.Equals("Pending Activation", StringComparison.OrdinalIgnoreCase)),
                ExpiredOrSuspendedCount = rows.Count(r => r.IsSubscribed && (r.SubscriptionStatus.Equals("Expired", StringComparison.OrdinalIgnoreCase) || r.SubscriptionStatus.Equals("Suspended", StringComparison.OrdinalIgnoreCase) || r.SubscriptionStatus.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))),
                NotSubscribedCount = rows.Count(r => !r.IsSubscribed)
            };
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> SaveSubscriptionAsync(SaveCustomerSubscriptionRequest request, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            if (request.ClientId <= 0 || string.IsNullOrWhiteSpace(request.ProductCode))
                return (false, "Customer and Product are required.", null);

            if (request.EndDate.Date <= request.StartDate.Date)
                return (false, "The end date must be after the start date.", null);

            if (request.LicenceCount <= 0)
                return (false, "Enter a user limit above 0.", null);

            string code = request.ProductCode.Trim().ToUpperInvariant();
            var existing = await _repository.GetByClientAndProductAsync(request.ClientId, code, cancellationToken);

            // Rule 1: Only Prowess ERP can be Core
            if (code.Equals("ERP", StringComparison.OrdinalIgnoreCase))
            {
                request.SubscriptionMode = "Core";
            }
            else
            {
                if (string.Equals(request.SubscriptionMode, "Core", StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "Only Prowess ERP can be set as the Core product.", null);
                }

                // Rule 2: ERP (Core) is required only for Business Suite (Umbrella app) or Integrated with ERP mode.
                // Standalone / Individual products (e.g. Planning, Service, CRM, HRMS) can be subscribed independently.
                string effectiveMode = code.Equals("BST", StringComparison.OrdinalIgnoreCase)
                    ? "Umbrella app"
                    : (!string.IsNullOrWhiteSpace(request.SubscriptionMode)
                        ? request.SubscriptionMode
                        : (existing?.SubscriptionMode ?? "Individual"));

                bool requiresErp = code.Equals("BST", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(effectiveMode, "Integrated with ERP", StringComparison.OrdinalIgnoreCase);

                if (requiresErp)
                {
                    var erpSub = await _repository.GetByClientAndProductAsync(request.ClientId, "ERP", cancellationToken);
                    if (erpSub == null || (!erpSub.SubscriptionStatus.Equals("Active", StringComparison.OrdinalIgnoreCase) && !erpSub.SubscriptionStatus.Equals("Trial", StringComparison.OrdinalIgnoreCase)))
                    {
                        string msg = code.Equals("BST", StringComparison.OrdinalIgnoreCase)
                            ? "Add Prowess ERP (Core) first before subscribing to Business Suite."
                            : "Add Prowess ERP (Core) first for 'Integrated with ERP' mode, or select 'Individual' mode for standalone use.";
                        return (false, msg, null);
                    }
                }

                request.SubscriptionMode = effectiveMode;
            }

            if (existing != null && request.LicenceCount < existing.LicencesUsed)
            {
                return (false, $"{existing.LicencesUsed} employees already use {existing.ProductName}. Remove access first or keep the limit at {existing.LicencesUsed} or more.", null);
            }

            if (existing != null &&
                (request.SubscriptionStatus.Equals("Suspended", StringComparison.OrdinalIgnoreCase) || request.SubscriptionStatus.Equals("Cancelled", StringComparison.OrdinalIgnoreCase)) &&
                string.IsNullOrWhiteSpace(request.Reason))
            {
                return (false, $"A reason is required when setting status to {request.SubscriptionStatus}.", null);
            }

            string shortCode = code.Replace("ERP_", "");
            if (shortCode.Length > 3) shortCode = shortCode[..3];

            string subCode = existing?.SubscriptionCode ?? $"SUB-{request.ClientId:D3}-{shortCode}";
            string envRef = existing?.EnvReference ?? $"ENV-CUST{request.ClientId:D3}-{shortCode}";

            int subId = await _repository.UpsertSubscriptionAsync(request, subCode, envRef, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                subCode,
                existing == null ? "CREATE" : "UPDATE",
                existing == null ? null : JsonSerializer.Serialize(existing),
                JsonSerializer.Serialize(new { after, request.Reason }),
                userId,
                userName,
                cancellationToken);

            return (true, existing == null ? "Subscription added." : "Subscription updated.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> UpdateStatusAsync(int subscriptionId, string status, string? reason, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            if (status.Equals("Suspended", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(reason))
                return (false, "A reason is required to suspend a subscription.", null);

            await _repository.UpdateStatusAsync(subscriptionId, status, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                $"STATUS_{status.ToUpperInvariant().Replace(" ", "_")}",
                JsonSerializer.Serialize(new { existing.SubscriptionStatus }),
                JsonSerializer.Serialize(new { SubscriptionStatus = status, Reason = reason }),
                userId,
                userName,
                cancellationToken);

            return (true, $"Subscription marked {status}.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            if (existing.StartDate.HasValue && newEndDate.Date <= existing.StartDate.Value.Date)
                return (false, "The end date must be after the start date.", null);

            await _repository.ExtendValidityAsync(subscriptionId, newEndDate, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                "CHANGE_VALIDITY",
                JsonSerializer.Serialize(new { existing.EndDate }),
                JsonSerializer.Serialize(new { EndDate = newEndDate.Date }),
                userId,
                userName,
                cancellationToken);

            return (true, "Subscription validity updated.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> RenewAsync(int subscriptionId, DateTime? newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            var baseDate = existing.EndDate.HasValue && existing.EndDate.Value.Date > DateTime.UtcNow.Date
                ? existing.EndDate.Value.Date
                : DateTime.UtcNow.Date;
            var targetEnd = newEndDate?.Date ?? baseDate.AddDays(365);

            if (targetEnd <= DateTime.UtcNow.Date && existing.EndDate.HasValue && targetEnd <= existing.EndDate.Value.Date)
                return (false, "The new end date must be after the current period.", null);

            await _repository.RenewAsync(subscriptionId, targetEnd, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                "RENEW",
                JsonSerializer.Serialize(new { existing.EndDate, existing.SubscriptionStatus }),
                JsonSerializer.Serialize(new { EndDate = targetEnd, SubscriptionStatus = "Active" }),
                userId,
                userName,
                cancellationToken);

            return (true, "Subscription renewed.", after);
        }

        public Task<IEnumerable<SubscriptionAuditItemDto>> GetHistoryAsync(string subscriptionCode, CancellationToken cancellationToken = default)
            => _auditRepository.GetByEntityAsync("CustomerSubscription", subscriptionCode, 50, cancellationToken);

        public Task<CustomerProductMatrixDto> GetMatrixAsync(string? search = null, CancellationToken cancellationToken = default)
            => _repository.GetCustomerProductMatrixAsync(search, cancellationToken);
    }
}
