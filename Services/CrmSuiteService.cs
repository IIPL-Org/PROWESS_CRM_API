using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface ICrmSuiteService
    {
        Task<IEnumerable<CrmSuiteDto>> GetAllActiveSuitesAsync(CancellationToken cancellationToken = default);
        Task<IEnumerable<CrmSuiteDto>> GetSuitesForUserAsync(int userId, CancellationToken cancellationToken = default);
    }

    public class CrmSuiteService : ICrmSuiteService
    {
        private readonly ICrmSuiteRepository _suiteRepository;

        public CrmSuiteService(ICrmSuiteRepository suiteRepository)
        {
            _suiteRepository = suiteRepository;
        }

        public async Task<IEnumerable<CrmSuiteDto>> GetAllActiveSuitesAsync(CancellationToken cancellationToken = default)
        {
            var suites = await _suiteRepository.GetAllActiveSuitesAsync(cancellationToken);
            return suites.Select(MapToDto);
        }

        public async Task<IEnumerable<CrmSuiteDto>> GetSuitesForUserAsync(int userId, CancellationToken cancellationToken = default)
        {
            var suites = await _suiteRepository.GetSuitesByUserIdAsync(userId, cancellationToken);
            return suites.Select(MapToDto);
        }

        private static CrmSuiteDto MapToDto(CrmSuiteMaster s) => new()
        {
            SuiteId = s.SuiteId,
            SuiteCode = s.SuiteCode,
            SuiteName = s.SuiteName,
            Description = s.Description,
            IconName = s.IconName,
            ThemeColor = s.ThemeColor
        };
    }
}
