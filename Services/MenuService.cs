using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IMenuService
    {
        Task<IEnumerable<MenuMaster>> GetMenusForRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null, IEnumerable<string>? roleCodes = null);
    }

    public class MenuService : IMenuService
    {
        private readonly IMenuRepository _menuRepository;

        public MenuService(IMenuRepository menuRepository)
        {
            _menuRepository = menuRepository;
        }

        public async Task<IEnumerable<MenuMaster>> GetMenusForRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null, IEnumerable<string>? roleCodes = null)
        {
            bool hasRoleIds = roleIds != null && roleIds.Any(id => id > 0);
            bool hasRoleCodes = roleCodes != null && roleCodes.Any(c => !string.IsNullOrWhiteSpace(c));
            if (string.IsNullOrWhiteSpace(roleName) && !hasRoleIds && !hasRoleCodes)
            {
                return await _menuRepository.GetAllMenusAsync(productCode);
            }

            return await _menuRepository.GetMenusByRoleAsync(roleName, productCode, roleIds, roleCodes);
        }
    }
}
