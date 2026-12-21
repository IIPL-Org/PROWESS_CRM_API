using System.Text.Json;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IProductAdminService
    {
        Task<IEnumerable<ProductAdminDto>> GetAllAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default);
        Task<ProductAdminDto?> GetByIdAsync(int productId, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> CreateAsync(CreateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message, ProductAdminDto? Data)> ToggleStatusAsync(int productId, bool isActive, int? userId, string? userName, CancellationToken cancellationToken = default);
        Task<(bool Success, string Message)> DeleteAsync(int productId, int? userId, string? userName, CancellationToken cancellationToken = default);
    }

    public class ProductAdminService : IProductAdminService
    {
        private readonly IProductAdminRepository _repository;
        private readonly IPlatformAuditRepository _auditRepository;

        public ProductAdminService(IProductAdminRepository repository, IPlatformAuditRepository auditRepository)
        {
            _repository = repository;
            _auditRepository = auditRepository;
        }

        public Task<IEnumerable<ProductAdminDto>> GetAllAsync(string? search = null, string? status = null, CancellationToken cancellationToken = default)
            => _repository.GetAllProductsAsync(search, status, cancellationToken);

        public Task<ProductAdminDto?> GetByIdAsync(int productId, CancellationToken cancellationToken = default)
            => _repository.GetByIdAsync(productId, cancellationToken);

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> CreateAsync(CreateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.ProductIdentifier) || string.IsNullOrWhiteSpace(request.ProductName))
            {
                return (false, "Product ID and Product Name are required.", null);
            }

            string code = string.IsNullOrWhiteSpace(request.ProductCode)
                ? request.ProductIdentifier.Trim().ToUpperInvariant().Replace("-", "_")
                : request.ProductCode.Trim().ToUpperInvariant();

            if (await _repository.ExistsByIdentifierOrCodeAsync(request.ProductIdentifier, code, null, cancellationToken))
            {
                return (false, $"Product ID '{request.ProductIdentifier}' or Code '{code}' already exists.", null);
            }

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

            return (true, "Product created successfully.", created);
        }

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> UpdateAsync(int productId, UpdateProductAdminRequest request, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.ProductName))
            {
                return (false, "Product Name is required.", null);
            }

            var existing = await _repository.GetByIdAsync(productId, cancellationToken);
            if (existing == null)
            {
                return (false, "Product not found.", null);
            }

            bool updated = await _repository.UpdateAsync(productId, request, userId, cancellationToken);
            if (!updated)
            {
                return (false, "Failed to update product.", null);
            }

            var after = await _repository.GetByIdAsync(productId, cancellationToken);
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

        public async Task<(bool Success, string Message, ProductAdminDto? Data)> ToggleStatusAsync(int productId, bool isActive, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetByIdAsync(productId, cancellationToken);
            if (existing == null)
            {
                return (false, "Product not found.", null);
            }

            await _repository.ToggleStatusAsync(productId, isActive, userId, cancellationToken);
            var after = await _repository.GetByIdAsync(productId, cancellationToken);

            await _auditRepository.LogAsync(
                "ProductMaster",
                existing.ProductIdentifier,
                isActive ? "ACTIVATE" : "DEACTIVATE",
                JsonSerializer.Serialize(new { existing.IsActive }),
                JsonSerializer.Serialize(new { IsActive = isActive }),
                userId,
                userName,
                cancellationToken);

            return (true, isActive ? "Product activated." : "Product deactivated.", after);
        }

        public async Task<(bool Success, string Message)> DeleteAsync(int productId, int? userId, string? userName, CancellationToken cancellationToken = default)
        {
            var existing = await _repository.GetByIdAsync(productId, cancellationToken);
            if (existing == null)
            {
                return (false, "Product not found.");
            }

            if (existing.SubscriptionCount > 0)
            {
                return (false, "A product with existing subscriptions cannot be deleted. Deactivate it instead.");
            }

            await _repository.DeleteAsync(productId, cancellationToken);
            await _auditRepository.LogAsync(
                "ProductMaster",
                existing.ProductIdentifier,
                "DELETE",
                JsonSerializer.Serialize(existing),
                null,
                userId,
                userName,
                cancellationToken);

            return (true, "Product deleted.");
        }
    }
}
