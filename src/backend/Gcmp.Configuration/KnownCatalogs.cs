namespace Gcmp.Configuration;

/// <summary>Capabilities implemented by the platform code that configuration may reference.</summary>
public static class KnownCatalogs
{
    public static readonly string[] Metrics =
    [
        "tasks.mine.open", "tasks.mine.overdue", "tasks.team.open", "tasks.mine.recent",
        "complaints.total", "complaints.open", "complaints.closed", "complaints.overdue",
        "complaints.byCategory", "complaints.byStatus", "complaints.byPriority", "complaints.byUnit",
        "complaints.processingTime", "complaints.overdueList", "complaints.submittedByMonth", "appeals.byLevel",
        "complaints.byType", "ratings.byService"
    ];

    /// <summary>complaints.status.&lt;statusCode&gt; counts complaints in a status.</summary>
    public const string StatusMetricPrefix = "complaints.status.";

    public static readonly string[] NavigationKeys =
    [
        "dashboard", "tasks", "complaints", "reports",
        "admin-users", "admin-roles", "admin-configuration", "admin-notification-templates", "admin-notification-deliveries", "admin-audit", "admin-retention"
    ];

    public static readonly string[] SystemLookupSources =
        ["complaint-types", "categories", "subcategories", "organization-units", "users", "roles", "statuses", "languages"];

    public static readonly string[] AssignmentModes = ["user", "unit", "clear"];
    public static readonly string[] DeploymentModes = ["SharedDatabase", "DedicatedDatabase"];
    public static readonly string[] ResponsibleUnitModes = ["routing", "assigned", "any"];
    public static readonly string[] WidgetTypes = ["stat", "bar", "list"];
    public static readonly string[] Confidentiality = ["public", "confidential", "anonymous"];

    public static bool IsKnownMetric(string metric) =>
        Metrics.Contains(metric) || metric.StartsWith(StatusMetricPrefix, StringComparison.Ordinal);
}
