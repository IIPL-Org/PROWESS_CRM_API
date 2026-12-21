using System.Net.Http.Json;
using System.Text.Json;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IEmployeeProductAccessService
    {
        Task<List<EmployeeSummaryDto>> GetEmployeesByClientAsync(int clientId, CancellationToken cancellationToken = default);
        Task<EmployeeAccessDetailDto?> GetEmployeeDetailAsync(int clientId, int empId, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> AssignAsync(AssignEmployeeProductRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> UpdateAsync(int accessId, UpdateEmployeeAccessRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> ToggleStatusAsync(int accessId, string accessStatus, int? actorId, string? actorName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message)> RemoveAsync(int accessId, int? actorId, string? actorName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, EmployeeSummaryDto? Data)> UpsertClientEmployeeAsync(int clientId, UpsertClientEmployeeRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, SyncEmployeesResultDto? Data)> SyncEmployeesS2SAsync(SyncClientEmployeesRequest req, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, SyncEmployeesResultDto? Data)> PullEmployeesFromProductAsync(int clientId, string productCode, string? search, int? actorId, string? actorName, CancellationToken cancellationToken = default);
    }

    public class EmployeeProductAccessService : IEmployeeProductAccessService
    {
        private readonly IEmployeeProductAccessRepository _repository;
        private readonly ISubscriptionAdminRepository _subscriptionRepository;
        private readonly IPlatformAuditRepository _auditRepository;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;

        public EmployeeProductAccessService(
            IEmployeeProductAccessRepository repository,
            ISubscriptionAdminRepository subscriptionRepository,
            IPlatformAuditRepository auditRepository,
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration)
        {
            _repository = repository;
            _subscriptionRepository = subscriptionRepository;
            _auditRepository = auditRepository;
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
        }

        public Task<List<EmployeeSummaryDto>> GetEmployeesByClientAsync(int clientId, CancellationToken cancellationToken = default)
            => _repository.GetEmployeesByClientAsync(clientId, cancellationToken);

        public async Task<EmployeeAccessDetailDto?> GetEmployeeDetailAsync(int clientId, int empId, CancellationToken cancellationToken = default)
        {
            var employee = await _repository.GetEmployeeAsync(clientId, empId, cancellationToken);
            if (employee == null) return null;

            var mappings = await _repository.GetMappingsByEmployeeAsync(clientId, empId, cancellationToken);
            var eligible = await _repository.GetEligibleSubscriptionsAsync(clientId, cancellationToken);

            return new EmployeeAccessDetailDto
            {
                Employee = employee,
                Mappings = mappings,
                EligibleSubscriptions = eligible
            };
        }

        public async Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> AssignAsync(AssignEmployeeProductRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            if (req.ClientId <= 0 || req.EmpId <= 0 || string.IsNullOrWhiteSpace(req.ProductCode))
                return (false, "Customer, Employee, and Product are required.", null);

            if (req.EffectiveFrom.HasValue && req.EffectiveTo.HasValue && req.EffectiveTo.Value.Date < req.EffectiveFrom.Value.Date)
                return (false, "Effective To date cannot be earlier than Effective From date.", null);

            var sub = await _subscriptionRepository.GetByClientAndProductAsync(req.ClientId, req.ProductCode, cancellationToken);
            if (sub == null || (!sub.SubscriptionStatus.Equals("Active", StringComparison.OrdinalIgnoreCase) && !sub.SubscriptionStatus.Equals("Trial", StringComparison.OrdinalIgnoreCase)))
            {
                return (false, "Access can only be given to a product the customer has an Active or Trial subscription for.", null);
            }

            if (string.Equals(req.AccessStatus, "Active", StringComparison.OrdinalIgnoreCase))
            {
                int currentActive = await _repository.GetActiveAccessCountForProductAsync(req.ClientId, req.ProductCode, cancellationToken);
                var existingMappings = await _repository.GetMappingsByEmployeeAsync(req.ClientId, req.EmpId, cancellationToken);
                bool alreadyActive = existingMappings.Any(m => m.ProductCode.Equals(req.ProductCode, StringComparison.OrdinalIgnoreCase) && m.AccessStatus.Equals("Active", StringComparison.OrdinalIgnoreCase));
                if (!alreadyActive && sub.LicenceCount > 0 && currentActive >= sub.LicenceCount)
                {
                    return (false, $"Licence limit reached ({currentActive} of {sub.LicenceCount}) for {sub.ProductName}.", null);
                }
            }

            int accessId = await _repository.UpsertAccessAsync(req, actorId, cancellationToken);
            await _repository.SyncSubscriptionActiveUsersAsync(req.ClientId, req.ProductCode, cancellationToken);
            var after = await _repository.GetAccessByIdAsync(accessId, cancellationToken);

            await _auditRepository.LogAsync(
                "EmployeeProductAccess",
                $"{req.ClientId}:{req.EmpId}:{req.ProductCode.ToUpperInvariant()}",
                "ASSIGN",
                null,
                JsonSerializer.Serialize(after),
                actorId,
                actorName,
                cancellationToken);

            return (true, "Product access assigned.", after);
        }

        public async Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> UpdateAsync(int accessId, UpdateEmployeeAccessRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetAccessByIdAsync(accessId, cancellationToken);
            if (existing == null) return (false, "Access mapping not found.", null);

            if (req.EffectiveFrom.HasValue && req.EffectiveTo.HasValue && req.EffectiveTo.Value.Date < req.EffectiveFrom.Value.Date)
                return (false, "Effective To date cannot be earlier than Effective From date.", null);

            await _repository.UpdateAccessAsync(accessId, req, actorId, cancellationToken);
            await _repository.SyncSubscriptionActiveUsersAsync(existing.ClientId, existing.ProductCode, cancellationToken);
            var after = await _repository.GetAccessByIdAsync(accessId, cancellationToken);

            await _auditRepository.LogAsync(
                "EmployeeProductAccess",
                $"{existing.ClientId}:{existing.EmpId}:{existing.ProductCode}",
                "UPDATE",
                JsonSerializer.Serialize(existing),
                JsonSerializer.Serialize(after),
                actorId,
                actorName,
                cancellationToken);

            return (true, "Product access updated.", after);
        }

        public async Task<(bool Success, string Message, EmployeeAccessMappingDto? Data)> ToggleStatusAsync(int accessId, string accessStatus, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetAccessByIdAsync(accessId, cancellationToken);
            if (existing == null) return (false, "Access mapping not found.", null);

            await _repository.UpdateAccessStatusAsync(accessId, accessStatus, actorId, cancellationToken);
            await _repository.SyncSubscriptionActiveUsersAsync(existing.ClientId, existing.ProductCode, cancellationToken);
            var after = await _repository.GetAccessByIdAsync(accessId, cancellationToken);

            await _auditRepository.LogAsync(
                "EmployeeProductAccess",
                $"{existing.ClientId}:{existing.EmpId}:{existing.ProductCode}",
                $"STATUS_{accessStatus.ToUpperInvariant()}",
                JsonSerializer.Serialize(new { existing.AccessStatus }),
                JsonSerializer.Serialize(new { AccessStatus = accessStatus }),
                actorId,
                actorName,
                cancellationToken);

            return (true, $"Access {accessStatus.ToLowerInvariant()}.", after);
        }

        public async Task<(bool Success, string Message)> RemoveAsync(int accessId, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetAccessByIdAsync(accessId, cancellationToken);
            if (existing == null) return (false, "Access mapping not found.");

            await _repository.DeleteAccessAsync(accessId, cancellationToken);
            await _repository.SyncSubscriptionActiveUsersAsync(existing.ClientId, existing.ProductCode, cancellationToken);

            await _auditRepository.LogAsync(
                "EmployeeProductAccess",
                $"{existing.ClientId}:{existing.EmpId}:{existing.ProductCode}",
                "REMOVE",
                JsonSerializer.Serialize(existing),
                null,
                actorId,
                actorName,
                cancellationToken);

            return (true, "Product access removed.");
        }

        public async Task<(bool Success, string Message, EmployeeSummaryDto? Data)> UpsertClientEmployeeAsync(int clientId, UpsertClientEmployeeRequest req, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(req.EmployeeCode) || string.IsNullOrWhiteSpace(req.FullName))
                return (false, "Employee Code and Full Name are required.", null);

            var client = await _repository.ResolveClientByIdOrCodeAsync(clientId, null, cancellationToken);
            if (client == null) return (false, "Customer not found.", null);

            var saved = await _repository.UpsertClientEmployeeAsync(client.Value.ClientId, client.Value.CustomerCode, req, actorId, cancellationToken);

            await _auditRepository.LogAsync(
                "ClientEmployee",
                $"{client.Value.CustomerCode}:{saved.EmployeeCode}",
                "UPSERT",
                null,
                JsonSerializer.Serialize(saved),
                actorId,
                actorName,
                cancellationToken);

            return (true, "Employee saved to global directory.", saved);
        }

        public async Task<(bool Success, string Message, SyncEmployeesResultDto? Data)> SyncEmployeesS2SAsync(SyncClientEmployeesRequest req, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(req.CustomerCode))
                return (false, "CustomerCode is required.", null);

            var client = await _repository.ResolveClientByIdOrCodeAsync(null, req.CustomerCode, cancellationToken);
            if (client == null) return (false, $"Customer '{req.CustomerCode}' not found.", null);

            string source = string.IsNullOrWhiteSpace(req.SourceProductCode) ? "ERP" : req.SourceProductCode.Trim().ToUpperInvariant();
            int synced = await _repository.BulkUpsertClientEmployeesAsync(client.Value.ClientId, client.Value.CustomerCode, source, req.Employees, null, cancellationToken);

            var result = new SyncEmployeesResultDto
            {
                CustomerCode = client.Value.CustomerCode,
                SourceProductCode = source,
                SyncedCount = synced
            };

            await _auditRepository.LogAsync(
                "ClientEmployeeSync",
                $"{client.Value.CustomerCode}:{source}",
                "S2S_PUSH",
                null,
                JsonSerializer.Serialize(result),
                null,
                $"S2S:{source}",
                cancellationToken);

            return (true, $"Synced {synced} employees for {client.Value.CustomerCode}.", result);
        }

        public async Task<(bool Success, string Message, SyncEmployeesResultDto? Data)> PullEmployeesFromProductAsync(int clientId, string productCode, string? search, int? actorId, string? actorName, CancellationToken cancellationToken = default)
        {
            var client = await _repository.ResolveClientByIdOrCodeAsync(clientId, null, cancellationToken);
            if (client == null) return (false, "Customer not found.", null);

            string prod = string.IsNullOrWhiteSpace(productCode) ? "ERP" : productCode.Trim().ToUpperInvariant();
            string? apiUrl = await _repository.ResolveProductApiUrlAsync(clientId, prod, cancellationToken);
            if (string.IsNullOrWhiteSpace(apiUrl))
            {
                return (false, $"No active API URL configured for {prod} in Tech Config for {client.Value.CustomerCode}.", null);
            }

            string? syncKey = _configuration["TenantRegistry:ApiKey"] ?? _configuration["CrmSync:ApiKey"];
            var http = _httpClientFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(15);

            var targetUrl = $"{apiUrl.TrimEnd('/')}/api/CrmSync/users-search";
            using var msg = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = JsonContent.Create(new { customerCode = client.Value.CustomerCode, search = search ?? string.Empty })
            };
            if (!string.IsNullOrWhiteSpace(syncKey))
            {
                msg.Headers.Add("X-CRM-Sync-Key", syncKey);
            }

            try
            {
                using var resp = await http.SendAsync(msg, cancellationToken);
                if (!resp.IsSuccessStatusCode)
                {
                    return (false, $"{prod} API returned HTTP {(int)resp.StatusCode} from {targetUrl}.", null);
                }

                var raw = await resp.Content.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(raw);
                var items = ExtractSyncItems(doc.RootElement);
                int synced = await _repository.BulkUpsertClientEmployeesAsync(client.Value.ClientId, client.Value.CustomerCode, prod, items, actorId, cancellationToken);

                var result = new SyncEmployeesResultDto
                {
                    CustomerCode = client.Value.CustomerCode,
                    SourceProductCode = prod,
                    SyncedCount = synced
                };

                await _auditRepository.LogAsync(
                    "ClientEmployeeSync",
                    $"{client.Value.CustomerCode}:{prod}",
                    "PULL_FROM_PRODUCT",
                    null,
                    JsonSerializer.Serialize(result),
                    actorId,
                    actorName,
                    cancellationToken);

                return (true, $"Synced {synced} employees from {prod}.", result);
            }
            catch (Exception ex)
            {
                return (false, $"Unable to reach {prod} API ({targetUrl}): {ex.Message}", null);
            }
        }

        private static List<SyncEmployeeItemDto> ExtractSyncItems(JsonElement root)
        {
            JsonElement arr = root;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("users", out var u) && u.ValueKind == JsonValueKind.Array) arr = u;
                else if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array) arr = d;
                else if (root.TryGetProperty("employees", out var e) && e.ValueKind == JsonValueKind.Array) arr = e;
            }

            var list = new List<SyncEmployeeItemDto>();
            if (arr.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                list.Add(new SyncEmployeeItemDto
                {
                    EmpId = el.TryGetProperty("empId", out var eid) && eid.TryGetInt32(out var idVal) ? idVal : null,
                    EmployeeCode = GetStr(el, "employeeCode") ?? GetStr(el, "userId") ?? GetStr(el, "coreUserId") ?? string.Empty,
                    FullName = GetStr(el, "fullName") ?? GetStr(el, "name") ?? string.Empty,
                    MobileNo = GetStr(el, "mobileNo") ?? GetStr(el, "mobile"),
                    Email = GetStr(el, "email"),
                    Department = GetStr(el, "department"),
                    Designation = GetStr(el, "designation"),
                    IsActive = !el.TryGetProperty("isActive", out var act) || act.ValueKind != JsonValueKind.False
                });
            }
            return list;
        }

        private static string? GetStr(JsonElement obj, string prop)
            => obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
