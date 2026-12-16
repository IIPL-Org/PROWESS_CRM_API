using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface IMenuService
    {
        Task<IEnumerable<MenuMaster>> GetMenusForRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null);
    }

    public class MenuService : IMenuService
    {
        private readonly IMenuRepository _menuRepository;

        public MenuService(IMenuRepository menuRepository)
        {
            _menuRepository = menuRepository;
        }

        public async Task<IEnumerable<MenuMaster>> GetMenusForRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null)
        {
            bool hasRoleIds = roleIds != null && roleIds.Any(id => id > 0);
            if (string.IsNullOrWhiteSpace(roleName) && !hasRoleIds)
            {
                return await _menuRepository.GetAllMenusAsync(productCode);
            }

            return await _menuRepository.GetMenusByRoleAsync(roleName, productCode, roleIds);
        }
    }
}
