using System.Text.Json;
using System.Text.RegularExpressions;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IProductAdminService
    {
        Task<IEnumerable<ProductAdminDto>> GetAllAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto?> GetByIdAsync(int productId, bool includeCustomers = false, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> CreateAsync(CreateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> ToggleStatusAsync(int productId, bool isActive, string? status, string? reason, int? userId, string? userName, CancellationToken cancellationToken = default);
    }

    public class ProductAdminService : IProductAdminService
    {
        private static readonly Regex ProductIdRegex = new(@"^[A-Z]{3}-[0-9]{3}$", RegexOptions.Compiled);
        private readonly IProductAdminRepository _repository;
        private readonly IPlatformAuditRepository _auditRepository;

        public ProductAdminService(IProductAdminRepository repository, IPlatformAuditRepository auditRepository)
        {
            _repository = repository;
            _auditRepository = auditRepository;
        }

        public Task<IEnumerable<ProductAdminDto>> GetAllAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default)
            => _repository.GetAllProductsAsync(search, status, cancellationToken);

        public Task<ProductAdminDto?> GetByIdAsync(int productId, bool includeCustomers = false, CancellationToken cancellationToken = default)
            => _repository.GetByIdAsync(productId, includeCustomers, cancellationToken);

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> CreateAsync(CreateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            string pid = (request.ProductIdentifier ?? string.Empty).Trim().ToUpperInvariant();
            if (!ProductIdRegex.IsMatch(pid))
            {
                return (false, "Product ID must look like TKT-001.", null);
            }

            if (string.IsNullOrWhiteSpace(request.ProductName))
            {
                return (false, "Enter a product name.", null);
            }

            string code = string.IsNullOrWhiteSpace(request.ProductCode)
                ? pid.Replace("-", "_")
                : request.ProductCode.Trim().ToUpperInvariant();

            if (await _repository.ExistsByIdentifierOrCodeAsync(pid, code, null, cancellationToken))
            {
                return (false, $"{pid} is already used by another product.", null);
            }

            request.ProductIdentifier = pid;
            request.ProductCode = code;
            var created = await _repository.CreateAsync(request, userId, cancellationToken);

            await _auditRepository.LogAsync(
                "ProductMaster",
                created.ProductIdentifier,
                "CREATE",
                null,
                JsonSerializer.Serialize(created),
                userId,
                userName,
                cancellationToken);

            return (true, $"{created.ProductName} added as Draft. Activate it when it is ready to sell.", created);
        }

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.ProductName))
            {
                return (false, "Enter a product name.", null);
            }

            var existing = await _repository.GetByIdAsync(productId, false, cancellationToken);
            if (existing == null)
            {
                return (false, "Product not found.", null);
            }

            bool updated = await _repository.UpdateAsync(productId, request, userId, cancellationToken);
            if (!updated)
            {
                return (false, "Failed to update product.", null);
            }

            var after = await _repository.GetByIdAsync(productId, false, cancellationToken);
            await _auditRepository.LogAsync(
                "ProductMaster",
                existing.ProductIdentifier,
                "UPDATE",
                JsonSerializer.Serialize(existing),
                JsonSerializer.Serialize(after),
                userId,
                userName,
                cancellationToken);

            return (true, "Product updated successfully.", after);
        }

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> ToggleStatusAsync(int productId, bool isActive, string? status, string? reason, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetByIdAsync(productId, false, cancellationToken);
            if (existing == null)
            {
                return (false, "Product not found.", null);
            }

            string targetStatus = !string.IsNullOrWhiteSpace(status)
                ? status.Trim()
                : (isActive ? "Active" : "Inactive");

            await _repository.ToggleStatusAsync(productId, isActive, targetStatus, userId, cancellationToken);
            var after = await _repository.GetByIdAsync(productId, false, cancellationToken);

            await _auditRepository.LogAsync(
                "ProductMaster",
                existing.ProductIdentifier,
                isActive ? "ACTIVATE" : "DEACTIVATE",
                JsonSerializer.Serialize(new { existing.Status, existing.IsActive }),
                JsonSerializer.Serialize(new { Status = targetStatus, IsActive = isActive, Reason = reason }),
                userId,
                userName,
                cancellationToken);

            return (true, isActive ? $"{existing.ProductName} activated." : $"{existing.ProductName} deactivated.", after);
        }
    }
}
