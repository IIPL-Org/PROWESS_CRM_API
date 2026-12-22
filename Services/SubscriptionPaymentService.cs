using System;
using System.Collections.Generic;
using System.Data;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PROWESS_CRM.Data;
using PROWESS_CRM.Models;

namespace PROWESS_CRM.Services
{
    public interface ISubscriptionPaymentService
    {
        Task<ApiResponse<CreateCheckoutSessionResponseDto>> CreateCheckoutSessionAsync(
            CreateCheckoutSessionRequestDto request,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<object>> ProcessWebhookAsync(
            string rawBody,
            string? signatureHeader,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<List<PlanPricingDto>>> GetPlanPricingAsync(
            string? productCode = null,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<PlanPricingDto>> UpdatePlanPricingAsync(
            UpdatePlanPricingRequestDto request,
            int actorUserId,
            CancellationToken cancellationToken = default);
    }

    public class SubscriptionPaymentService : ISubscriptionPaymentService
    {
        private readonly IDbConnectionFactory _connectionFactory;
        private readonly ITrialRegistrationService _trialService;
        private readonly IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<SubscriptionPaymentService> _logger;

        public SubscriptionPaymentService(
            IDbConnectionFactory connectionFactory,
            ITrialRegistrationService trialService,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            ILogger<SubscriptionPaymentService> logger)
        {
            _connectionFactory = connectionFactory;
            _trialService = trialService;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public async Task<ApiResponse<CreateCheckoutSessionResponseDto>> CreateCheckoutSessionAsync(
            CreateCheckoutSessionRequestDto request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.CustomerCode))
            {
                return ApiResponse<CreateCheckoutSessionResponseDto>.FailureResponse("CustomerCode is required.");
            }

            string customerCode = request.CustomerCode.Trim().ToUpperInvariant();
            string productCode = string.IsNullOrWhiteSpace(request.ProductCode)
                ? "HRMS"
                : request.ProductCode.Trim().ToUpperInvariant();
            string planCode = NormalizePlanCode(request.PlanCode);

            using var conn = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsurePaymentTablesAsync(conn, cancellationToken);

            // 1. Resolve Client
            int? clientId = null;
            string clientName = string.Empty;
            string? contactEmail = null;
            string? contactPhone = null;

            const string clientSql = @"
                SELECT TOP 1
                    c.Client_Id,
                    c.Client_Name,
                    c.Is_Active,
                    c.Official_Email,
                    c.Contact_Number
                FROM dbo.Client_Master c
                WHERE UPPER(LTRIM(RTRIM(c.Customer_Code))) = @CustomerCode;";

            using (var cmd = new SqlCommand(clientSql, conn))
            {
                cmd.Parameters.AddWithValue("@CustomerCode", customerCode);
                using var r = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await r.ReadAsync(cancellationToken))
                {
                    string isActive = r["Is_Active"]?.ToString()?.Trim().ToUpperInvariant() ?? "N";
                    if (isActive != "Y")
                    {
                        return ApiResponse<CreateCheckoutSessionResponseDto>.FailureResponse(
                            $"Client '{customerCode}' is inactive.");
                    }

                    clientId = Convert.ToInt32(r["Client_Id"]);
                    clientName = r["Client_Name"]?.ToString() ?? customerCode;
                    contactEmail = r["Official_Email"]?.ToString();
                    contactPhone = r["Contact_Number"]?.ToString();
                }
            }

            if (!clientId.HasValue)
            {
                return ApiResponse<CreateCheckoutSessionResponseDto>.FailureResponse(
                    $"Client '{customerCode}' not found.");
            }

            // 2. Lookup plan pricing
            var pricing = await GetActivePlanPriceAsync(conn, productCode, planCode, cancellationToken);
            if (pricing == null)
            {
                return ApiResponse<CreateCheckoutSessionResponseDto>.FailureResponse(
                    $"Active pricing for product '{productCode}' and plan '{planCode}' was not found.");
            }

            string orderRef = $"SUB-{productCode}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();
            string? gatewayOrderId = null;
            string checkoutUrl = BuildFallbackCheckoutUrl(
                request.ReturnUrl, orderRef, pricing.Amount, pricing.Currency, customerCode, productCode, planCode);

            string provider = _configuration["SubscriptionPayment:Provider"]?.Trim() ?? string.Empty;
            string keyId = _configuration["SubscriptionPayment:KeyId"]?.Trim() ?? string.Empty;
            string keySecret = _configuration["SubscriptionPayment:KeySecret"]?.Trim() ?? string.Empty;
            string templateUrl = _configuration["SubscriptionPayment:HostedCheckoutUrlTemplate"]?.Trim() ?? string.Empty;

            if (provider.Equals("Razorpay", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(keyId) &&
                !string.IsNullOrWhiteSpace(keySecret))
            {
                var rzpResult = await TryCreateRazorpayPaymentLinkAsync(
                    keyId, keySecret, orderRef, pricing.Amount, pricing.Currency,
                    customerCode, clientName, productCode, planCode,
                    contactEmail, contactPhone, request.ReturnUrl, cancellationToken);

                if (rzpResult.Success)
                {
                    gatewayOrderId = rzpResult.GatewayOrderId;
                    checkoutUrl = rzpResult.CheckoutUrl;
                }
                else
                {
                    return ApiResponse<CreateCheckoutSessionResponseDto>.FailureResponse(
                        rzpResult.ErrorMessage ?? "Failed to initialize Razorpay checkout session.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(templateUrl))
            {
                checkoutUrl = templateUrl
                    .Replace("{orderRef}", Uri.EscapeDataString(orderRef), StringComparison.OrdinalIgnoreCase)
                    .Replace("{amount}", pricing.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                    .Replace("{currency}", Uri.EscapeDataString(pricing.Currency), StringComparison.OrdinalIgnoreCase)
                    .Replace("{customerCode}", Uri.EscapeDataString(customerCode), StringComparison.OrdinalIgnoreCase)
                    .Replace("{productCode}", Uri.EscapeDataString(productCode), StringComparison.OrdinalIgnoreCase)
                    .Replace("{planCode}", Uri.EscapeDataString(planCode), StringComparison.OrdinalIgnoreCase)
                    .Replace("{returnUrl}", Uri.EscapeDataString(request.ReturnUrl ?? string.Empty), StringComparison.OrdinalIgnoreCase);
            }

            // 3. Persist PENDING payment record
            const string insertSql = @"
                INSERT INTO dbo.Client_Subscription_Payment
                (
                    Client_Id, Customer_Code, Product_Code, Plan_Code,
                    Amount, Currency, Order_Ref, Gateway_Order_Id,
                    Payment_Status, Checkout_Url, Return_Url, Created_Date
                )
                VALUES
                (
                    @ClientId, @CustomerCode, @ProductCode, @PlanCode,
                    @Amount, @Currency, @OrderRef, @GatewayOrderId,
                    'PENDING', @CheckoutUrl, @ReturnUrl, GETDATE()
                );";

            using (var insCmd = new SqlCommand(insertSql, conn))
            {
                insCmd.Parameters.AddWithValue("@ClientId", clientId.Value);
                insCmd.Parameters.AddWithValue("@CustomerCode", customerCode);
                insCmd.Parameters.AddWithValue("@ProductCode", productCode);
                insCmd.Parameters.AddWithValue("@PlanCode", planCode);
                insCmd.Parameters.AddWithValue("@Amount", pricing.Amount);
                insCmd.Parameters.AddWithValue("@Currency", pricing.Currency);
                insCmd.Parameters.AddWithValue("@OrderRef", orderRef);
                insCmd.Parameters.AddWithValue("@GatewayOrderId", (object?)gatewayOrderId ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("@CheckoutUrl", checkoutUrl);
                insCmd.Parameters.AddWithValue("@ReturnUrl", (object?)request.ReturnUrl ?? DBNull.Value);
                await insCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            return ApiResponse<CreateCheckoutSessionResponseDto>.SuccessResponse(
                new CreateCheckoutSessionResponseDto
                {
                    CheckoutUrl = checkoutUrl,
                    OrderRef = orderRef,
                    Amount = pricing.Amount,
                    Currency = pricing.Currency
                },
                "Checkout session created.");
        }

        public async Task<ApiResponse<object>> ProcessWebhookAsync(
            string rawBody,
            string? signatureHeader,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return ApiResponse<object>.FailureResponse("Empty webhook payload.");
            }

            string webhookSecret = _configuration["SubscriptionPayment:WebhookSecret"]?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(webhookSecret))
            {
                if (string.IsNullOrWhiteSpace(signatureHeader) ||
                    !VerifyHmacSha256Signature(rawBody, signatureHeader, webhookSecret))
                {
                    _logger.LogWarning("Rejected SubscriptionPayment webhook due to invalid signature.");
                    return ApiResponse<object>.FailureResponse("Invalid webhook signature.");
                }
            }

            SubscriptionPaymentWebhookDto? payload;
            try
            {
                payload = JsonSerializer.Deserialize<SubscriptionPaymentWebhookDto>(
                    rawBody,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invalid JSON in SubscriptionPayment webhook.");
                return ApiResponse<object>.FailureResponse("Invalid JSON payload.");
            }

            if (payload == null)
            {
                return ApiResponse<object>.FailureResponse("Invalid webhook payload.");
            }

            string? orderRef = payload.OrderRef
                ?? payload.Payload?.Order?.Entity?.Receipt
                ?? GetNote(payload, "orderRef");
            string? gatewayOrderId = payload.GatewayOrderId
                ?? payload.Payload?.Payment?.Entity?.OrderId
                ?? payload.Payload?.Order?.Entity?.Id;
            string? gatewayPaymentId = payload.GatewayPaymentId
                ?? payload.Payload?.Payment?.Entity?.Id;
            string status = (payload.Status
                ?? payload.Payload?.Payment?.Entity?.Status
                ?? payload.Event
                ?? string.Empty).Trim().ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(orderRef) && string.IsNullOrWhiteSpace(gatewayOrderId))
            {
                return ApiResponse<object>.FailureResponse("OrderRef or GatewayOrderId is required.");
            }

            using var conn = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsurePaymentTablesAsync(conn, cancellationToken);

            // Lookup payment row
            int paymentId = 0;
            int clientId = 0;
            string customerCode = string.Empty;
            string productCode = string.Empty;
            string planCode = "Annual";
            string currentStatus = string.Empty;

            const string findSql = @"
                SELECT TOP 1
                    Payment_Id, Client_Id, Customer_Code, Product_Code, Plan_Code, Payment_Status, Order_Ref
                FROM dbo.Client_Subscription_Payment
                WHERE (@OrderRef IS NOT NULL AND Order_Ref = @OrderRef)
                   OR (@GatewayOrderId IS NOT NULL AND Gateway_Order_Id = @GatewayOrderId)
                ORDER BY Payment_Id DESC;";

            using (var cmd = new SqlCommand(findSql, conn))
            {
                cmd.Parameters.AddWithValue("@OrderRef", (object?)orderRef ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@GatewayOrderId", (object?)gatewayOrderId ?? DBNull.Value);

                using var r = await cmd.ExecuteReaderAsync(cancellationToken);
                if (await r.ReadAsync(cancellationToken))
                {
                    paymentId = Convert.ToInt32(r["Payment_Id"]);
                    clientId = Convert.ToInt32(r["Client_Id"]);
                    customerCode = r["Customer_Code"]?.ToString() ?? string.Empty;
                    productCode = r["Product_Code"]?.ToString() ?? "HRMS";
                    planCode = r["Plan_Code"]?.ToString() ?? "Annual";
                    currentStatus = r["Payment_Status"]?.ToString()?.Trim().ToUpperInvariant() ?? "PENDING";
                    orderRef ??= r["Order_Ref"]?.ToString();
                }
            }

            if (paymentId == 0)
            {
                return ApiResponse<object>.FailureResponse("Matching payment order not found.");
            }

            if (currentStatus == "PAID")
            {
                return ApiResponse<object>.SuccessResponse(
                    new { OrderRef = orderRef, Status = "PAID", AlreadyProcessed = true },
                    "Payment already processed.");
            }

            bool isPaid = status is "paid" or "captured" or "success" or "succeeded"
                or "payment.captured" or "order.paid" or "payment_link.paid";

            if (!isPaid)
            {
                const string failSql = @"
                    UPDATE dbo.Client_Subscription_Payment
                    SET Payment_Status = 'FAILED',
                        Gateway_Payment_Id = COALESCE(@GatewayPaymentId, Gateway_Payment_Id),
                        Webhook_Payload = @RawBody,
                        Updated_Date = GETDATE()
                    WHERE Payment_Id = @PaymentId;";

                using var fCmd = new SqlCommand(failSql, conn);
                fCmd.Parameters.AddWithValue("@PaymentId", paymentId);
                fCmd.Parameters.AddWithValue("@GatewayPaymentId", (object?)gatewayPaymentId ?? DBNull.Value);
                fCmd.Parameters.AddWithValue("@RawBody", rawBody);
                await fCmd.ExecuteNonQueryAsync(cancellationToken);

                return ApiResponse<object>.SuccessResponse(
                    new { OrderRef = orderRef, Status = "FAILED" },
                    "Payment marked as failed.");
            }

            // Mark PAID
            const string markPaidSql = @"
                UPDATE dbo.Client_Subscription_Payment
                SET Payment_Status = 'PAID',
                    Gateway_Payment_Id = COALESCE(@GatewayPaymentId, Gateway_Payment_Id),
                    Paid_Date = GETDATE(),
                    Webhook_Payload = @RawBody,
                    Updated_Date = GETDATE()
                WHERE Payment_Id = @PaymentId;";

            using (var pCmd = new SqlCommand(markPaidSql, conn))
            {
                pCmd.Parameters.AddWithValue("@PaymentId", paymentId);
                pCmd.Parameters.AddWithValue("@GatewayPaymentId", (object?)gatewayPaymentId ?? DBNull.Value);
                pCmd.Parameters.AddWithValue("@RawBody", rawBody);
                await pCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Promote trial if pending/active/expired/suspended, else extend paid subscription
            int? trialIdToConvert = null;
            const string trialSql = @"
                SELECT TOP 1 Trial_Id, Trial_Status
                FROM dbo.Client_Trial_Details
                WHERE Client_Id = @ClientId
                  AND UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode
                ORDER BY Trial_Id DESC;";

            using (var tCmd = new SqlCommand(trialSql, conn))
            {
                tCmd.Parameters.AddWithValue("@ClientId", clientId);
                tCmd.Parameters.AddWithValue("@ProductCode", productCode.Trim().ToUpperInvariant());
                using var r = await tCmd.ExecuteReaderAsync(cancellationToken);
                if (await r.ReadAsync(cancellationToken))
                {
                    string trialStatus = r["Trial_Status"]?.ToString()?.Trim().ToUpperInvariant() ?? string.Empty;
                    if (trialStatus != "CONVERTED")
                    {
                        trialIdToConvert = Convert.ToInt32(r["Trial_Id"]);
                    }
                }
            }

            if (trialIdToConvert.HasValue)
            {
                var convertResult = await _trialService.ConvertToPaidAsync(
                    new ConvertTrialToPaidRequestDto
                    {
                        ClientId = clientId,
                        TrialIds = new List<int> { trialIdToConvert.Value },
                        ActorUserId = 1,
                        SubscriptionType = planCode,
                        Remarks = $"Self-service checkout payment ({orderRef})"
                    },
                    cancellationToken);

                if (convertResult == null || convertResult.ConvertedTrialIds == null || convertResult.ConvertedTrialIds.Count == 0)
                {
                    return ApiResponse<object>.FailureResponse(
                        $"Payment recorded, but trial conversion failed: {convertResult?.Message ?? "No trial converted."}");
                }
            }
            else
            {
                await ExtendOrActivatePaidSubscriptionAsync(conn, clientId, productCode, planCode, cancellationToken);
            }

            return ApiResponse<object>.SuccessResponse(
                new
                {
                    OrderRef = orderRef,
                    CustomerCode = customerCode,
                    ProductCode = productCode,
                    PlanCode = planCode,
                    Status = "PAID"
                },
                "Payment processed and subscription activated.");
        }

        public async Task<ApiResponse<List<PlanPricingDto>>> GetPlanPricingAsync(
            string? productCode = null,
            CancellationToken cancellationToken = default)
        {
            using var conn = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsurePaymentTablesAsync(conn, cancellationToken);

            var list = new List<PlanPricingDto>();
            const string sql = @"
                SELECT Pricing_Id, Product_Code, Plan_Code, Plan_Name, Amount, Currency, Duration_Months, Is_Active, Updated_Date
                FROM dbo.Subscription_Plan_Pricing
                WHERE (@ProductCode IS NULL OR UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode)
                ORDER BY Product_Code, Duration_Months, Pricing_Id;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue(
                "@ProductCode",
                string.IsNullOrWhiteSpace(productCode)
                    ? DBNull.Value
                    : productCode.Trim().ToUpperInvariant());

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                list.Add(new PlanPricingDto
                {
                    PricingId = Convert.ToInt32(r["Pricing_Id"]),
                    ProductCode = r["Product_Code"]?.ToString() ?? string.Empty,
                    PlanCode = r["Plan_Code"]?.ToString() ?? string.Empty,
                    PlanName = r["Plan_Name"]?.ToString() ?? string.Empty,
                    Amount = Convert.ToDecimal(r["Amount"]),
                    Currency = r["Currency"]?.ToString() ?? "INR",
                    DurationMonths = Convert.ToInt32(r["Duration_Months"]),
                    IsActive = (r["Is_Active"]?.ToString()?.Trim().ToUpperInvariant() ?? "Y") == "Y",
                    UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
                });
            }

            return ApiResponse<List<PlanPricingDto>>.SuccessResponse(list, "Plan pricing loaded.");
        }

        public async Task<ApiResponse<PlanPricingDto>> UpdatePlanPricingAsync(
            UpdatePlanPricingRequestDto request,
            int actorUserId,
            CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.ProductCode) || string.IsNullOrWhiteSpace(request.PlanCode))
            {
                return ApiResponse<PlanPricingDto>.FailureResponse("ProductCode and PlanCode are required.");
            }

            string productCode = request.ProductCode.Trim().ToUpperInvariant();
            string planCode = NormalizePlanCode(request.PlanCode);
            string planName = string.IsNullOrWhiteSpace(request.PlanName) ? planCode : request.PlanName.Trim();
            string currency = string.IsNullOrWhiteSpace(request.Currency)
                ? (_configuration["SubscriptionPayment:Currency"]?.Trim() ?? "INR")
                : request.Currency.Trim().ToUpperInvariant();
            int durationMonths = request.DurationMonths ?? DefaultDurationMonths(planCode);
            string isActive = request.IsActive ? "Y" : "N";

            using var conn = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
            await EnsurePaymentTablesAsync(conn, cancellationToken);

            const string upsertSql = @"
                IF EXISTS (
                    SELECT 1 FROM dbo.Subscription_Plan_Pricing
                    WHERE UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode
                      AND UPPER(LTRIM(RTRIM(Plan_Code))) = UPPER(@PlanCode)
                )
                BEGIN
                    UPDATE dbo.Subscription_Plan_Pricing
                    SET Plan_Name = @PlanName,
                        Amount = @Amount,
                        Currency = @Currency,
                        Duration_Months = @DurationMonths,
                        Is_Active = @IsActive,
                        Updated_By = @ActorUserId,
                        Updated_Date = GETDATE()
                    WHERE UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode
                      AND UPPER(LTRIM(RTRIM(Plan_Code))) = UPPER(@PlanCode);
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.Subscription_Plan_Pricing
                    (Product_Code, Plan_Code, Plan_Name, Amount, Currency, Duration_Months, Is_Active, Updated_By, Updated_Date)
                    VALUES
                    (@ProductCode, @PlanCode, @PlanName, @Amount, @Currency, @DurationMonths, @IsActive, @ActorUserId, GETDATE());
                END

                SELECT TOP 1 Pricing_Id, Product_Code, Plan_Code, Plan_Name, Amount, Currency, Duration_Months, Is_Active, Updated_Date
                FROM dbo.Subscription_Plan_Pricing
                WHERE UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode
                  AND UPPER(LTRIM(RTRIM(Plan_Code))) = UPPER(@PlanCode);";

            using var cmd = new SqlCommand(upsertSql, conn);
            cmd.Parameters.AddWithValue("@ProductCode", productCode);
            cmd.Parameters.AddWithValue("@PlanCode", planCode);
            cmd.Parameters.AddWithValue("@PlanName", planName);
            cmd.Parameters.AddWithValue("@Amount", request.Amount);
            cmd.Parameters.AddWithValue("@Currency", currency);
            cmd.Parameters.AddWithValue("@DurationMonths", durationMonths);
            cmd.Parameters.AddWithValue("@IsActive", isActive);
            cmd.Parameters.AddWithValue("@ActorUserId", actorUserId);

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await r.ReadAsync(cancellationToken))
            {
                var dto = new PlanPricingDto
                {
                    PricingId = Convert.ToInt32(r["Pricing_Id"]),
                    ProductCode = r["Product_Code"]?.ToString() ?? productCode,
                    PlanCode = r["Plan_Code"]?.ToString() ?? planCode,
                    PlanName = r["Plan_Name"]?.ToString() ?? planName,
                    Amount = Convert.ToDecimal(r["Amount"]),
                    Currency = r["Currency"]?.ToString() ?? currency,
                    DurationMonths = Convert.ToInt32(r["Duration_Months"]),
                    IsActive = (r["Is_Active"]?.ToString()?.Trim().ToUpperInvariant() ?? "Y") == "Y",
                    UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
                };

                return ApiResponse<PlanPricingDto>.SuccessResponse(dto, "Plan pricing updated.");
            }

            return ApiResponse<PlanPricingDto>.FailureResponse("Failed to update plan pricing.");
        }

        private async Task EnsurePaymentTablesAsync(SqlConnection conn, CancellationToken cancellationToken)
        {
            const string ddlSql = @"
                IF OBJECT_ID('dbo.Subscription_Plan_Pricing', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Subscription_Plan_Pricing (
                        Pricing_Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        Product_Code NVARCHAR(30) NOT NULL,
                        Plan_Code NVARCHAR(50) NOT NULL,
                        Plan_Name NVARCHAR(100) NOT NULL,
                        Amount DECIMAL(18,2) NOT NULL,
                        Currency NVARCHAR(10) NOT NULL CONSTRAINT DF_PlanPricing_Currency DEFAULT 'INR',
                        Duration_Months INT NOT NULL,
                        Is_Active CHAR(1) NOT NULL CONSTRAINT DF_PlanPricing_IsActive DEFAULT 'Y',
                        Updated_By INT NULL,
                        Updated_Date DATETIME NOT NULL CONSTRAINT DF_PlanPricing_Updated DEFAULT GETDATE()
                    );
                    CREATE UNIQUE INDEX UX_Subscription_Plan_Pricing ON dbo.Subscription_Plan_Pricing (Product_Code, Plan_Code);
                END

                IF NOT EXISTS (SELECT 1 FROM dbo.Subscription_Plan_Pricing)
                BEGIN
                    INSERT INTO dbo.Subscription_Plan_Pricing (Product_Code, Plan_Code, Plan_Name, Amount, Currency, Duration_Months, Is_Active)
                    VALUES
                        ('HRMS', 'Monthly', 'HRMS Monthly Plan', 2999.00, 'INR', 1, 'Y'),
                        ('HRMS', 'Annual', 'HRMS Annual Plan', 29990.00, 'INR', 12, 'Y'),
                        ('HRMS', 'Multi-Year', 'HRMS Multi-Year (3 Yr)', 79990.00, 'INR', 36, 'Y'),
                        ('HRMS', 'Perpetual + AMC', 'HRMS Perpetual + AMC', 149990.00, 'INR', 120, 'Y'),
                        ('ERP', 'Monthly', 'ERP Monthly Plan', 4999.00, 'INR', 1, 'Y'),
                        ('ERP', 'Annual', 'ERP Annual Plan', 49990.00, 'INR', 12, 'Y'),
                        ('ERP', 'Multi-Year', 'ERP Multi-Year (3 Yr)', 129990.00, 'INR', 36, 'Y'),
                        ('ERP', 'Perpetual + AMC', 'ERP Perpetual + AMC', 249990.00, 'INR', 120, 'Y');
                END

                IF OBJECT_ID('dbo.Client_Subscription_Payment', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Client_Subscription_Payment (
                        Payment_Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        Client_Id INT NOT NULL,
                        Customer_Code NVARCHAR(50) NOT NULL,
                        Product_Code NVARCHAR(30) NOT NULL,
                        Plan_Code NVARCHAR(50) NOT NULL,
                        Amount DECIMAL(18,2) NOT NULL,
                        Currency NVARCHAR(10) NOT NULL CONSTRAINT DF_ClientSubPay_Currency DEFAULT 'INR',
                        Order_Ref NVARCHAR(100) NOT NULL,
                        Gateway_Order_Id NVARCHAR(150) NULL,
                        Gateway_Payment_Id NVARCHAR(150) NULL,
                        Payment_Status NVARCHAR(30) NOT NULL CONSTRAINT DF_ClientSubPay_Status DEFAULT 'PENDING',
                        Checkout_Url NVARCHAR(1000) NULL,
                        Return_Url NVARCHAR(1000) NULL,
                        Webhook_Payload NVARCHAR(MAX) NULL,
                        Paid_Date DATETIME NULL,
                        Created_Date DATETIME NOT NULL CONSTRAINT DF_ClientSubPay_Created DEFAULT GETDATE(),
                        Updated_Date DATETIME NULL
                    );
                    CREATE UNIQUE INDEX UX_Client_Subscription_Payment_OrderRef ON dbo.Client_Subscription_Payment (Order_Ref);
                END";

            using var cmd = new SqlCommand(ddlSql, conn);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task<PlanPricingDto?> GetActivePlanPriceAsync(
            SqlConnection conn,
            string productCode,
            string planCode,
            CancellationToken cancellationToken)
        {
            const string sql = @"
                SELECT TOP 1 Pricing_Id, Product_Code, Plan_Code, Plan_Name, Amount, Currency, Duration_Months, Is_Active, Updated_Date
                FROM dbo.Subscription_Plan_Pricing
                WHERE UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode
                  AND UPPER(LTRIM(RTRIM(Plan_Code))) = UPPER(@PlanCode)
                  AND Is_Active = 'Y';";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@ProductCode", productCode);
            cmd.Parameters.AddWithValue("@PlanCode", planCode);

            using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await r.ReadAsync(cancellationToken))
            {
                return new PlanPricingDto
                {
                    PricingId = Convert.ToInt32(r["Pricing_Id"]),
                    ProductCode = r["Product_Code"]?.ToString() ?? productCode,
                    PlanCode = r["Plan_Code"]?.ToString() ?? planCode,
                    PlanName = r["Plan_Name"]?.ToString() ?? planCode,
                    Amount = Convert.ToDecimal(r["Amount"]),
                    Currency = r["Currency"]?.ToString() ?? "INR",
                    DurationMonths = Convert.ToInt32(r["Duration_Months"]),
                    IsActive = true,
                    UpdatedDate = r["Updated_Date"] == DBNull.Value ? null : Convert.ToDateTime(r["Updated_Date"])
                };
            }

            return null;
        }

        private static async Task ExtendOrActivatePaidSubscriptionAsync(
            SqlConnection conn,
            int clientId,
            string productCode,
            string planCode,
            CancellationToken cancellationToken)
        {
            DateTime startDate = DateTime.Today;
            DateTime? endDate = planCode switch
            {
                "Monthly" => startDate.AddMonths(1),
                "Annual" => startDate.AddYears(1),
                "Multi-Year" => startDate.AddYears(3),
                "Perpetual + AMC" => null,
                _ => startDate.AddYears(1)
            };
            DateTime? renewalDate = planCode == "Perpetual + AMC"
                ? startDate.AddYears(1)
                : endDate;

            const string sql = @"
                UPDATE dbo.Client_Subscription
                SET Subscription_Type = @PlanCode,
                    Start_Date = CASE WHEN End_Date IS NOT NULL AND End_Date >= GETDATE() THEN Start_Date ELSE @StartDate END,
                    End_Date = CASE
                        WHEN @EndDate IS NULL THEN NULL
                        WHEN End_Date IS NOT NULL AND End_Date >= GETDATE() THEN DATEADD(MONTH, @Months, End_Date)
                        ELSE @EndDate
                    END,
                    Renewal_Date = CASE
                        WHEN @RenewalDate IS NULL THEN NULL
                        WHEN Renewal_Date IS NOT NULL AND Renewal_Date >= GETDATE() THEN DATEADD(MONTH, @Months, Renewal_Date)
                        ELSE @RenewalDate
                    END,
                    Subscription_Status = 'Active',
                    Is_Active = 'Y',
                    Updated_Date = GETDATE()
                WHERE Client_Id = @ClientId
                  AND UPPER(LTRIM(RTRIM(Product_Code))) = @ProductCode;";

            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@ClientId", clientId);
            cmd.Parameters.AddWithValue("@ProductCode", productCode.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("@PlanCode", planCode);
            cmd.Parameters.AddWithValue("@StartDate", startDate);
            cmd.Parameters.AddWithValue("@EndDate", (object?)endDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@RenewalDate", (object?)renewalDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Months", DefaultDurationMonths(planCode));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task<(bool Success, string? GatewayOrderId, string CheckoutUrl, string? ErrorMessage)> TryCreateRazorpayPaymentLinkAsync(
            string keyId,
            string keySecret,
            string orderRef,
            decimal amount,
            string currency,
            string customerCode,
            string clientName,
            string productCode,
            string planCode,
            string? email,
            string? phone,
            string? returnUrl,
            CancellationToken cancellationToken)
        {
            try
            {
                var client = _httpClientFactory.CreateClient();
                string auth = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{keyId}:{keySecret}"));
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", auth);

                var payload = new
                {
                    amount = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero),
                    currency = currency,
                    reference_id = orderRef,
                    description = $"Prowess {productCode} - {planCode} ({customerCode})",
                    customer = new
                    {
                        name = clientName,
                        email = string.IsNullOrWhiteSpace(email) ? null : email,
                        contact = string.IsNullOrWhiteSpace(phone) ? null : phone
                    },
                    notes = new Dictionary<string, string>
                    {
                        ["orderRef"] = orderRef,
                        ["customerCode"] = customerCode,
                        ["productCode"] = productCode,
                        ["planCode"] = planCode
                    },
                    callback_url = string.IsNullOrWhiteSpace(returnUrl) ? null : returnUrl,
                    callback_method = string.IsNullOrWhiteSpace(returnUrl) ? null : "get"
                };

                using var content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    Encoding.UTF8,
                    "application/json");

                using var response = await client.PostAsync(
                    "https://api.razorpay.com/v1/payment_links",
                    content,
                    cancellationToken);

                string json = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Razorpay payment link creation failed ({Status}): {Body}", response.StatusCode, json);
                    return (false, null, string.Empty, $"Payment gateway error ({(int)response.StatusCode}).");
                }

                using var doc = JsonDocument.Parse(json);
                string? linkId = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                string? shortUrl = doc.RootElement.TryGetProperty("short_url", out var urlProp) ? urlProp.GetString() : null;

                if (string.IsNullOrWhiteSpace(shortUrl))
                {
                    return (false, null, string.Empty, "Payment gateway did not return a checkout URL.");
                }

                return (true, linkId, shortUrl, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error calling Razorpay payment links API.");
                return (false, null, string.Empty, "Failed to reach payment gateway.");
            }
        }

        private static string BuildFallbackCheckoutUrl(
            string? returnUrl,
            string orderRef,
            decimal amount,
            string currency,
            string customerCode,
            string productCode,
            string planCode)
        {
            string baseTarget = string.IsNullOrWhiteSpace(returnUrl) ? "/subscription-checkout" : returnUrl.Trim();
            string sep = baseTarget.Contains('?') ? "&" : "?";
            return $"{baseTarget}{sep}orderRef={Uri.EscapeDataString(orderRef)}&amount={amount:0.00}&currency={Uri.EscapeDataString(currency)}&customerCode={Uri.EscapeDataString(customerCode)}&productCode={Uri.EscapeDataString(productCode)}&planCode={Uri.EscapeDataString(planCode)}";
        }

        private static bool VerifyHmacSha256Signature(string rawBody, string providedSignature, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            byte[] computedBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody));
            string computedHex = Convert.ToHexString(computedBytes).ToLowerInvariant();
            string normalizedProvided = providedSignature.Trim().ToLowerInvariant();

            byte[] a = Encoding.UTF8.GetBytes(computedHex);
            byte[] b = Encoding.UTF8.GetBytes(normalizedProvided);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        private static string? GetNote(SubscriptionPaymentWebhookDto dto, string key)
        {
            if (dto.Payload?.Payment?.Entity?.Notes != null &&
                dto.Payload.Payment.Entity.Notes.TryGetValue(key, out var pVal))
            {
                return pVal;
            }
            if (dto.Payload?.Order?.Entity?.Notes != null &&
                dto.Payload.Order.Entity.Notes.TryGetValue(key, out var oVal))
            {
                return oVal;
            }
            return null;
        }

        private static string NormalizePlanCode(string? planCode)
        {
            if (string.IsNullOrWhiteSpace(planCode)) return "Annual";
            string trimmed = planCode.Trim();
            if (trimmed.Equals("Monthly", StringComparison.OrdinalIgnoreCase)) return "Monthly";
            if (trimmed.Equals("Annual", StringComparison.OrdinalIgnoreCase)) return "Annual";
            if (trimmed.Equals("Multi-Year", StringComparison.OrdinalIgnoreCase)) return "Multi-Year";
            if (trimmed.Equals("Perpetual + AMC", StringComparison.OrdinalIgnoreCase)) return "Perpetual + AMC";
            return trimmed;
        }

        private static int DefaultDurationMonths(string planCode) => planCode switch
        {
            "Monthly" => 1,
            "Annual" => 12,
            "Multi-Year" => 36,
            "Perpetual + AMC" => 120,
            _ => 12
        };
    }
}
