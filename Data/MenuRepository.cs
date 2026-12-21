using System.Data;
using Microsoft.Data.SqlClient;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface IMenuRepository
    {
        Task<IEnumerable<MenuMaster>> GetMenusByRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null, IEnumerable<string>? roleCodes = null);
        Task<IEnumerable<MenuMaster>> GetAllMenusAsync(string? productCode = null);
    }

    public class MenuRepository : IMenuRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        private static readonly Dictionary<string, string[]> RoleAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["HR"] = new[] { "HR", "HR Specialist" },
            ["HR Specialist"] = new[] { "HR Specialist", "HR" },
            ["Admin"] = new[] { "Admin", "Administrator" },
            ["Administrator"] = new[] { "Administrator", "Admin" }
        };

        private static readonly Dictionary<string, string[]> ProductAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ADMIN"] = new[] { "ADMIN", "CRM" },
            ["CRM"] = new[] { "CRM", "ADMIN" },
            ["ERP"] = new[] { "ERP", "PAYROLL" },
            ["PAYROLL"] = new[] { "PAYROLL", "ERP" },
            ["TICKET"] = new[] { "TICKET", "ESPORTAL" },
            ["ESPORTAL"] = new[] { "ESPORTAL", "TICKET" }
        };

        public MenuRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<IEnumerable<MenuMaster>> GetMenusByRoleAsync(string roleName, string? productCode = null, IEnumerable<int>? roleIds = null, IEnumerable<string>? roleCodes = null)
        {
            var menus = await FetchActiveMenusAsync();
            var roleIdSet = roleIds?.Where(id => id > 0).ToHashSet();
            var roleCodeSet = roleCodes?
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return menus
                .Where(m => MatchesRole(m, roleName, roleIdSet, roleCodeSet) && MatchesProduct(m, productCode))
                .ToList();
        }

        public async Task<IEnumerable<MenuMaster>> GetAllMenusAsync(string? productCode = null)
        {
            var menus = await FetchActiveMenusAsync();

            return menus
                .Where(m => MatchesProduct(m, productCode))
                .ToList();
        }

        private async Task<List<MenuMaster>> FetchActiveMenusAsync()
        {
            var menus = new List<MenuMaster>();

            using var conn = await _connectionFactory.CreateConnectionAsync();
            using var cmd = conn.CreateCommand();

            cmd.CommandText = @"
                SELECT 
                    MenuId,
                    MenuLabel AS Title,
                    MenuPath AS Route,
                    MenuIcon AS IconName,
                    ParentMenuId AS ParentId,
                    SortOrder,
                    AllowedRoles AS Roles,
                    CASE WHEN COL_LENGTH('dbo.MenuMaster', 'AllowedRoleIds') IS NOT NULL THEN AllowedRoleIds ELSE NULL END AS AllowedRoleIds,
                    IsActive,
                    'Main' AS Category,
                    Product_Code,
                    Is_Common
                FROM dbo.MenuMaster
                WHERE IsActive = 1
                ORDER BY SortOrder ASC;";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                menus.Add(MapMenuFromReader(reader));
            }

            return menus;
        }

        private static bool MatchesRole(MenuMaster menu, string? roleName, HashSet<int>? roleIdSet, HashSet<string>? roleCodeSet)
        {
            // Admin role always sees all active menus for the selected suite
            bool isAdmin = string.Equals(roleName?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(roleName?.Trim(), "Administrator", StringComparison.OrdinalIgnoreCase)
                || (roleCodeSet != null && roleCodeSet.Contains("ADMIN"));
            if (isAdmin)
            {
                return true;
            }

            // When AllowedRoleIds is populated on MenuMaster, match strictly against the user's RoleIds
            if (roleIdSet != null && roleIdSet.Count > 0 && !string.IsNullOrWhiteSpace(menu.AllowedRoleIds))
            {
                var allowedIds = menu.AllowedRoleIds
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                return allowedIds.Any(idStr => int.TryParse(idStr, out int id) && roleIdSet.Contains(id));
            }

            // Fallback when AllowedRoleIds is null/empty: match AllowedRoles string using roleName and all assigned roleCodes
            if (MatchesRole(menu.Roles, roleName))
            {
                return true;
            }

            if (roleCodeSet != null && roleCodeSet.Count > 0)
            {
                return roleCodeSet.Any(rc => MatchesRole(menu.Roles, rc));
            }

            return false;
        }

        private static bool MatchesRole(string? allowedRoles, string? roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(allowedRoles))
            {
                return true;
            }

            var normalizedRole = roleName.Trim();
            var candidates = RoleAliases.TryGetValue(normalizedRole, out var aliases)
                ? aliases
                : new[] { normalizedRole };

            var roleTokens = allowedRoles
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return roleTokens.Any(token =>
                candidates.Any(candidate => string.Equals(token, candidate, StringComparison.OrdinalIgnoreCase)));
        }

        private static bool MatchesProduct(MenuMaster menu, string? productCode)
        {
            if (string.IsNullOrWhiteSpace(productCode) || menu.IsCommon || string.IsNullOrWhiteSpace(menu.ProductCode))
            {
                return true;
            }

            var normalizedProduct = productCode.Trim();
            var candidates = ProductAliases.TryGetValue(normalizedProduct, out var aliases)
                ? aliases
                : new[] { normalizedProduct };

            var menuProduct = menu.ProductCode.Trim();
            return candidates.Any(candidate => string.Equals(menuProduct, candidate, StringComparison.OrdinalIgnoreCase));
        }

        private static MenuMaster MapMenuFromReader(IDataRecord reader)
        {
            string title = GetStringSafe(reader, "Title");
            if (string.IsNullOrEmpty(title)) title = GetStringSafe(reader, "MenuLabel");
            if (string.IsNullOrEmpty(title)) title = GetStringSafe(reader, "MenuName");

            string route = GetStringSafe(reader, "Route");
            if (string.IsNullOrEmpty(route)) route = GetStringSafe(reader, "MenuPath");

            string iconName = GetStringSafe(reader, "IconName");
            if (string.IsNullOrEmpty(iconName)) iconName = GetStringSafe(reader, "MenuIcon");

            int? parentId = GetNullableInt(reader, "ParentId") ?? GetNullableInt(reader, "ParentMenuId");

            string roles = GetStringSafe(reader, "Roles");
            if (string.IsNullOrEmpty(roles)) roles = GetStringSafe(reader, "AllowedRoles", "Admin,HR,Manager,User");

            string? allowedRoleIds = GetNullableString(reader, "AllowedRoleIds");

            string? productCode = GetNullableString(reader, "ProductCode") ?? GetNullableString(reader, "Product_Code");
            bool isCommon = GetBoolSafe(reader, "IsCommon") || GetBoolSafe(reader, "Is_Common");

            return new MenuMaster
            {
                MenuId = GetIntSafe(reader, "MenuId"),
                Title = title,
                Route = route,
                IconName = iconName,
                ParentId = parentId,
                SortOrder = GetIntSafe(reader, "SortOrder"),
                Roles = roles,
                AllowedRoleIds = allowedRoleIds,
                IsActive = GetBoolSafe(reader, "IsActive"),
                Category = GetStringSafe(reader, "Category", "Main"),
                ProductCode = productCode,
                IsCommon = isCommon
            };
        }

        private static int GetIntSafe(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? 0 : Convert.ToInt32(r.GetValue(ord)); }
            catch { return 0; }
        }

        private static int? GetNullableInt(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? null : Convert.ToInt32(r.GetValue(ord)); }
            catch { return null; }
        }

        private static string GetStringSafe(IDataRecord r, string col, string defaultVal = "")
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? defaultVal : r.GetString(ord); }
            catch { return defaultVal; }
        }

        private static string? GetNullableString(IDataRecord r, string col)
        {
            try { int ord = r.GetOrdinal(col); return r.IsDBNull(ord) ? null : r.GetString(ord); }
            catch { return null; }
        }

        private static bool GetBoolSafe(IDataRecord r, string col)
        {
            try
            {
                int ord = r.GetOrdinal(col);
                if (r.IsDBNull(ord)) return false;
                var val = r.GetValue(ord);
                if (val is bool b) return b;
                if (val is int i) return i == 1;
                var s = val.ToString()?.Trim().ToUpper();
                return s == "1" || s == "TRUE" || s == "Y";
            }
            catch { return false; }
        }
    }
}
