using Microsoft.Data.SqlClient;
using PROWESS_CRM.Data;

namespace PROWESS_CRM.Services
{
    /// <summary>
    /// Daily background job that expires past-due Active/Trial subscriptions and logs 30/7/1-day expiry warnings.
    /// </summary>
    public class SubscriptionExpiryHostedService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<SubscriptionExpiryHostedService> _logger;

        public SubscriptionExpiryHostedService(IServiceScopeFactory scopeFactory, ILogger<SubscriptionExpiryHostedService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessExpirationsAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in SubscriptionExpiryHostedService.");
                }

                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }
        }

        private async Task ProcessExpirationsAsync(CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            var factory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            var auditRepo = scope.ServiceProvider.GetRequiredService<IPlatformAuditRepository>();

            using var conn = await factory.CreateConnectionAsync(ct);

            // 1. Expire past-due Active / Trial subscriptions
            var expiredList = new List<(int SubId, string SubCode, string PrevStatus)>();
            using (var cmd = (SqlCommand)conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT
                        Subscription_Id,
                        COALESCE(NULLIF(LTRIM(RTRIM(Subscription_Code)), ''), CAST(Subscription_Id AS VARCHAR(20))) AS SubCode,
                        Subscription_Status
                    FROM dbo.Client_Subscription
                    WHERE Subscription_Status IN ('Active', 'Trial')
                      AND End_Date IS NOT NULL
                      AND CAST(End_Date AS DATE) < CAST(GETUTCDATE() AS DATE);";
                using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    expiredList.Add((
                        Convert.ToInt32(r["Subscription_Id"]),
                        r["SubCode"]?.ToString() ?? string.Empty,
                        r["Subscription_Status"]?.ToString() ?? "Active"
                    ));
                }
            }

            foreach (var item in expiredList)
            {
                using var upd = (SqlCommand)conn.CreateCommand();
                upd.CommandText = @"
                    UPDATE dbo.Client_Subscription
                    SET Subscription_Status = 'Expired',
                        Is_Active = 'N',
                        Modified_Date = GETUTCDATE()
                    WHERE Subscription_Id = @SubId;";
                upd.Parameters.AddWithValue("@SubId", item.SubId);
                await upd.ExecuteNonQueryAsync(ct);

                await auditRepo.LogAsync(
                    "CustomerSubscription",
                    item.SubCode,
                    "AUTO_EXPIRE",
                    $"{{\"SubscriptionStatus\":\"{item.PrevStatus}\"}}",
                    "{\"SubscriptionStatus\":\"Expired\"}",
                    null,
                    "System Daily Job",
                    ct);
            }

            // 2. Log 30 / 7 / 1 day expiry warnings
            using var warnCmd = (SqlCommand)conn.CreateCommand();
            warnCmd.CommandText = @"
                SELECT Client_Id, Product_Code, DATEDIFF(DAY, CAST(GETUTCDATE() AS DATE), CAST(End_Date AS DATE)) AS DaysLeft
                FROM dbo.Client_Subscription
                WHERE Subscription_Status IN ('Active', 'Trial')
                  AND End_Date IS NOT NULL
                  AND DATEDIFF(DAY, CAST(GETUTCDATE() AS DATE), CAST(End_Date AS DATE)) IN (30, 7, 1);";
            using var wr = await warnCmd.ExecuteReaderAsync(ct);
            while (await wr.ReadAsync(ct))
            {
                _logger.LogInformation(
                    "Subscription expiry warning: ClientId={ClientId}, Product={Product}, DaysLeft={DaysLeft}.",
                    wr["Client_Id"], wr["Product_Code"], wr["DaysLeft"]);
            }
        }
    }
}
