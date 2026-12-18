namespace itsm.WebApi.Configuration;

public sealed class DeploymentOptions
{
    public const string SaaS = "SaaS";
    public const string OnPremise = "OnPremise";

    public string DeploymentMode { get; set; } = SaaS;

    public bool IsOnPremise =>
        string.Equals(DeploymentMode, OnPremise, StringComparison.OrdinalIgnoreCase);
}
