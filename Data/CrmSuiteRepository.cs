using System.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Data
{
    public interface ICrmSuiteRepository
    {
        Task<IEnumerable<CrmSuiteMaster>> GetAllActiveSuitesAsync(CancellationToken cancellationToken = default);
        Task<IEnumerable<CrmSuiteMaster>> GetSuitesByUserIdAsync(int userId, CancellationToken cancellationToken = default);
    }

    public class CrmSuiteRepository : ICrmSuiteRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly ILogger<CrmSuiteRepository> _logger;

        private static readonly List<CrmSuiteMaster> DefaultSuites = new()
        {
            new CrmSuiteMaster { SuiteId = 1, SuiteCode = "ADMIN", SuiteName = "Admin Suit", Description = "Central Administration, Client Management & Licensing", IconName = "MdAdminPanelSettings", ThemeColor = "#2563eb", SortOrder = 1, IsActive = true },
            new CrmSuiteMaster { SuiteId = 2, SuiteCode = "HRMS", SuiteName = "Prowess HRMS Connect", Description = "Human Resource Management, Workforce Ops & Payroll Processing", IconName = "MdPeople", ThemeColor = "#059669", SortOrder = 2, IsActive = true },
            new CrmSuiteMaster { SuiteId = 3, SuiteCode = "ERP", SuiteName = "Prowess ERP Connect", Description = "Enterprise Resource Planning, Accounts & Business Operations", IconName = "MdPayments", ThemeColor = "#7c3aed", SortOrder = 3, IsActive = true },
            new CrmSuiteMaster { SuiteId = 4, SuiteCode = "TICKET", SuiteName = "Prowess Ticket", Description = "Helpdesk, Ticketing & Support Management", IconName = "MdConfirmationNumber", ThemeColor = "#d97706", SortOrder = 4, IsActive = true }
        };

        public CrmSuiteRepository(IDbConnectionFactory connectionFactory, ILogger<CrmSuiteRepository> logger)
        {
            _connectionFactory = connectionFactory;
            _logger = logger;
        }

        public async Task<IEnumerable<CrmSuiteMaster>> GetAllActiveSuitesAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
                using var cmd = conn.CreateCommand();

                cmd.CommandText = @"
                    IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Crm_Suite_Master]') AND type in (N'U'))
                    BEGIN
                        SELECT Suite_Id, Suite_Code, Suite_Name, Description, Icon_Name, Theme_Color, Sort_Order, Is_Active
                        FROM dbo.Crm_Suite_Master
                        WHERE Is_Active = 1
                        ORDER BY Sort_Order ASC;
                    END
                    ELSE IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Product_Master]') AND type in (N'U'))
                    BEGIN
                        SELECT Product_Id AS Suite_Id, Product_Code AS Suite_Code, Product_Name AS Suite_Name, Description, Icon_Name, Theme_Color, Sort_Order, Is_Active
                        FROM dbo.Product_Master
                        WHERE Is_Active = 1
                        ORDER BY Sort_Order ASC;
                    END
                    ELSE
                    BEGIN
                        SELECT 0 AS Suite_Id, '' AS Suite_Code, '' AS Suite_Name, '' AS Description, '' AS Icon_Name, '' AS Theme_Color, 0 AS Sort_Order, 0 AS Is_Active
                        WHERE 1 = 0;
                    END";

                var list = new List<CrmSuiteMaster>();
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    list.Add(MapSuite(reader));
                }

                return list.Count > 0 ? list : DefaultSuites;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to query Crm_Suite_Master from database. Returning default suite list.");
                return DefaultSuites;
            }
        }

        public async Task<IEnumerable<CrmSuiteMaster>> GetSuitesByUserIdAsync(int userId, CancellationToken cancellationToken = default)
        {
            try
            {
                using var conn = await _connectionFactory.CreateConnectionAsync(cancellationToken);
                using var cmd = conn.CreateCommand();

                cmd.CommandText = @"
                    IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Suites]') AND type in (N'U'))
                       AND EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Crm_Suite_Master]') AND type in (N'U'))
                    BEGIN
                        SELECT s.Suite_Id, s.Suite_Code, s.Suite_Name, s.Description, s.Icon_Name, s.Theme_Color, s.Sort_Order, s.Is_Active
                        FROM dbo.User_Suites us
                        INNER JOIN dbo.Crm_Suite_Master s ON us.Suite_Id = s.Suite_Id
                        WHERE us.User_Id = @UserId AND s.Is_Active = 1
                        ORDER BY s.Sort_Order ASC;
                    END
                    ELSE IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[User_Products]') AND type in (N'U'))
                    BEGIN
                        SELECT p.Product_Id AS Suite_Id, p.Product_Code AS Suite_Code, p.Product_Name AS Suite_Name, p.Description, p.Icon_Name, p.Theme_Color, p.Sort_Order, p.Is_Active
                        FROM dbo.User_Products up
                        INNER JOIN dbo.Product_Master p ON up.Product_Id = p.Product_Id
                        WHERE up.User_Id = @UserId AND p.Is_Active = 1
                        ORDER BY p.Sort_Order ASC;
                    END
                    ELSE
                    BEGIN
                        SELECT 0 AS Suite_Id, '' AS Suite_Code, '' AS Suite_Name, '' AS Description, '' AS Icon_Name, '' AS Theme_Color, 0 AS Sort_Order, 0 AS Is_Active
                        WHERE 1 = 0;
                    END";

                var param = cmd.CreateParameter();
                param.ParameterName = "@UserId";
                param.Value = userId;
                cmd.Parameters.Add(param);

                var list = new List<CrmSuiteMaster>();
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    list.Add(MapSuite(reader));
                }

                if (list.Count > 0)
                {
                    return list;
                }

                return await GetAllActiveSuitesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to query User_Suites for UserId {UserId}. Returning all active suites.", userId);
                return await GetAllActiveSuitesAsync(cancellationToken);
            }
        }

        private static CrmSuiteMaster MapSuite(IDataRecord record)
        {
            return new CrmSuiteMaster
            {
                SuiteId = Convert.ToInt32(record["Suite_Id"]),
                SuiteCode = record["Suite_Code"]?.ToString() ?? string.Empty,
                SuiteName = record["Suite_Name"]?.ToString() ?? string.Empty,
                Description = record["Description"] == DBNull.Value ? null : record["Description"]?.ToString(),
                IconName = record["Icon_Name"] == DBNull.Value ? "MdLayers" : record["Icon_Name"]?.ToString(),
                ThemeColor = record["Theme_Color"] == DBNull.Value ? "#2563eb" : record["Theme_Color"]?.ToString() ?? "#2563eb",
                SortOrder = record["Sort_Order"] == DBNull.Value ? 0 : Convert.ToInt32(record["Sort_Order"]),
                IsActive = record["Is_Active"] != DBNull.Value && Convert.ToBoolean(record["Is_Active"])
            };
        }
    }
}
