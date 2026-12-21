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
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> UpdateStatusAsync(int subscriptionId, string status, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> RenewAsync(int subscriptionId, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<IEnumerable<SubscriptionAuditItemDto>> GetHistoryAsync(string subscriptionCode, CancellationToken cancellationToken = default);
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

            if (request.EndDate.Date < request.StartDate.Date)
                return (false, "Subscription end date cannot be earlier than start date.", null);

            if (request.LicenceCount <= 0)
                return (false, "Licence / user limit must be greater than 0.", null);

            string code = request.ProductCode.Trim().ToUpperInvariant();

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

                // Rule 2: Prowess ERP (Core) is mandatory before Business Suite (BST) or any other product can be subscribed
                var erpSub = await _repository.GetByClientAndProductAsync(request.ClientId, "ERP", cancellationToken);
                if (erpSub == null)
                {
                    return (false, "Prowess ERP (Core) must be subscribed first before subscribing to Business Suite or other products.", null);
                }

                if (code.Equals("BST", StringComparison.OrdinalIgnoreCase))
                {
                    request.SubscriptionMode = "Umbrella app";
                }
            }

            var existing = await _repository.GetByClientAndProductAsync(request.ClientId, code, cancellationToken);
            if (existing != null && request.LicenceCount < existing.LicencesUsed)
            {
                return (false, $"Licence limit ({request.LicenceCount}) cannot be less than licences currently used ({existing.LicencesUsed}).", null);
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
                JsonSerializer.Serialize(after),
                userId,
                userName,
                cancellationToken);

            return (true, existing == null ? "Subscription added." : "Subscription updated.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> UpdateStatusAsync(int subscriptionId, string status, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            await _repository.UpdateStatusAsync(subscriptionId, status, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                $"STATUS_{status.ToUpperInvariant().Replace(" ", "_")}",
                JsonSerializer.Serialize(new { existing.SubscriptionStatus }),
                JsonSerializer.Serialize(new { SubscriptionStatus = status }),
                userId,
                userName,
                cancellationToken);

            return (true, $"Subscription marked {status}.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> ExtendValidityAsync(int subscriptionId, DateTime newEndDate, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            if (existing.StartDate.HasValue && newEndDate.Date < existing.StartDate.Value.Date)
                return (false, "New end date cannot be before start date.", null);

            await _repository.ExtendValidityAsync(subscriptionId, newEndDate, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                "EXTEND_VALIDITY",
                JsonSerializer.Serialize(new { existing.EndDate }),
                JsonSerializer.Serialize(new { EndDate = newEndDate.Date }),
                userId,
                userName,
                cancellationToken);

            return (true, "Subscription validity extended.", after);
        }

        public async Task<(bool Success, string Message, CustomerSubscriptionRowDto? Data)> RenewAsync(int subscriptionId, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);
            if (existing == null) return (false, "Subscription not found.", null);

            var baseDate = existing.EndDate.HasValue && existing.EndDate.Value.Date > DateTime.UtcNow.Date
                ? existing.EndDate.Value.Date
                : DateTime.UtcNow.Date;
            var newEndDate = baseDate.AddYears(1);

            await _repository.RenewAsync(subscriptionId, newEndDate, userId, cancellationToken);
            var after = await _repository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken);

            await _auditRepository.LogAsync(
                "CustomerSubscription",
                existing.SubscriptionCode ?? subscriptionId.ToString(),
                "RENEW",
                JsonSerializer.Serialize(new { existing.EndDate, existing.SubscriptionStatus }),
                JsonSerializer.Serialize(new { EndDate = newEndDate, SubscriptionStatus = "Active" }),
                userId,
                userName,
                cancellationToken);

            return (true, "Subscription renewed for 1 year.", after);
        }

        public Task<IEnumerable<SubscriptionAuditItemDto>> GetHistoryAsync(string subscriptionCode, CancellationToken cancellationToken = default)
            => _auditRepository.GetByEntityAsync("CustomerSubscription", subscriptionCode, 50, cancellationToken);
    }
}
