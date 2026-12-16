using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace PROWESS_CRM.Models
{
    public class CreateCheckoutSessionRequestDto
    {
        [Required]
        public string CustomerCode { get; set; } = string.Empty;

        public string ProductCode { get; set; } = "HRMS";

        /// <summary>
        /// Monthly, Annual, Multi-Year, or Perpetual + AMC
        /// </summary>
        [Required]
        public string PlanCode { get; set; } = "Annual";

        public string? ReturnUrl { get; set; }
    }

    public class CreateCheckoutSessionResponseDto
    {
        public string CheckoutUrl { get; set; } = string.Empty;
        public string OrderRef { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
    }

    public class PlanPricingDto
    {
        public int PricingId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string PlanCode { get; set; } = string.Empty;
        public string PlanName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public int DurationMonths { get; set; }
        public bool IsActive { get; set; }
        public DateTime? UpdatedDate { get; set; }
    }

    public class UpdatePlanPricingRequestDto
    {
        [Required]
        public string ProductCode { get; set; } = string.Empty;

        [Required]
        public string PlanCode { get; set; } = string.Empty;

        public string? PlanName { get; set; }

        [Range(0.01, 99999999)]
        public decimal Amount { get; set; }

        public string? Currency { get; set; }

        public int? DurationMonths { get; set; }

        public bool IsActive { get; set; } = true;
    }

    public class SubscriptionPaymentWebhookDto
    {
        public string? OrderRef { get; set; }
        public string? GatewayOrderId { get; set; }
        public string? GatewayPaymentId { get; set; }
        public string? Status { get; set; }
        public string? Event { get; set; }
        public string? CustomerCode { get; set; }
        public string? ProductCode { get; set; }
        public string? PlanCode { get; set; }

        // Optional Razorpay-style nested payload support
        public RazorpayWebhookPayload? Payload { get; set; }
    }

    public class RazorpayWebhookPayload
    {
        public RazorpayPaymentWrapper? Payment { get; set; }
        public RazorpayOrderWrapper? Order { get; set; }
    }

    public class RazorpayPaymentWrapper
    {
        public RazorpayPaymentEntity? Entity { get; set; }
    }

    public class RazorpayOrderWrapper
    {
        public RazorpayOrderEntity? Entity { get; set; }
    }

    public class RazorpayPaymentEntity
    {
        public string? Id { get; set; }
        [JsonPropertyName("order_id")]
        public string? OrderId { get; set; }
        public string? Status { get; set; }
        public Dictionary<string, string>? Notes { get; set; }
    }

    public class RazorpayOrderEntity
    {
        public string? Id { get; set; }
        public string? Receipt { get; set; }
        public Dictionary<string, string>? Notes { get; set; }
    }
}
