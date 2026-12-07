namespace RungVault.ActivationService;

/// <summary>What a purchase is worth. Defined in the "Plans" section of the configuration; edit it to match your price list.</summary>
public sealed class Plan
{
    public string Tier { get; set; } = "";
    /// <summary>"any", "local" or "server".</summary>
    public string Edition { get; set; } = "any";
    /// <summary>"perpetual" or "subscription".</summary>
    public string Kind { get; set; } = "perpetual";
    public string[] Modules { get; set; } = [];
    public int? Users { get; set; }
    public int? Clients { get; set; }
    public int? Devices { get; set; }
    /// <summary>Floating license: people signed in at the same time on a server (null: no limit).</summary>
    public int? Concurrent { get; set; }
    /// <summary>Subscription: months of validity from the purchase.</summary>
    public int? TermMonths { get; set; }
    /// <summary>Perpetual: months of updates included from the purchase (null: all versions).</summary>
    public int? MaintenanceMonths { get; set; }
    /// <summary>How many different installations may use one code (re-activating the same installation is always free).</summary>
    public int MaxActivations { get; set; } = 2;
}

public sealed class ActivationOptions
{
    /// <summary>Key id that goes in the license ("k1", "k2"...). It must match a key trusted by the application.</summary>
    public string Kid { get; set; } = "";
    /// <summary>PKCS#8 private key in base64. Prefer the environment variable Activation__PrivateKey, set from a secret store.</summary>
    public string? PrivateKey { get; set; }
    /// <summary>Alternative: path of the file written by <c>rungvault-license keygen</c>.</summary>
    public string? PrivateKeyFile { get; set; }
    public string DbPath { get; set; } = "activation.db";
    /// <summary>Bearer token for the administration endpoints. Required.</summary>
    public string AdminToken { get; set; } = "";
    /// <summary>Shared secret for the purchase webhook (HMAC-SHA256 of the body, hex, in the X-Signature header). Empty: webhook disabled.</summary>
    public string WebhookSecret { get; set; } = "";
    public Dictionary<string, Plan> Plans { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
