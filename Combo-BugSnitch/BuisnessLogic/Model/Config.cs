using System.Security.AccessControl;

public class Config
{
    public Logging Logging { get; set; }
    public ConnectionStrings ConnectionStrings { get; set; }
    public string AllowedHosts { get; set; }
    public Anthropic Anthropic { get; set; }
    public KubernetesWatcher KubernetesWatcher { get; set; }
    public BugReport BugReport { get; set; }
    public Slack Slack { get; set; }
    public AzureDevOps AzureDevOps { get; set; }
    public Ngrok Ngrok { get; set; }
    public Jira Jira { get; set; }
    public SummaryConfig Summary { get; set; } = new();
}

public class SummaryConfig
{
    public bool Enabled { get; set; } = true;
    public string Cron { get; set; } = "0 15 * * 5";
    public string TimeZone { get; set; } = "Europe/Stockholm";
    public string JiraBrowseBaseUrl { get; set; } = "";
}

public class Jira
{
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; }
    public string Email { get; set; }
    public string ApiToken { get; set; }
    public string ProjectKey { get; set; }
    public int BoardId { get; set; }
    public string CheckMyPrTransition { get; set; }
    public string ReporterAccountId { get; set; }
}

public class Logging
{
    public LogLevel LogLevel { get; set; }
}

public class LogLevel
{
    public string Default { get; set; }
    public string Microsoft_AspNetCore { get; set; }
}

public class ConnectionStrings
{
    public string Postgres { get; set; }
}

public class Anthropic
{
    public string ApiKey { get; set; }
    public string Model { get; set; }
    public bool UseMock { get; set; }
}

public class PodConfig
{
    public int SystemId { get; set; }
    public string Name { get; set; }
    public string LabelSelector { get; set; }
    public string RepoPath { get; set; }
    public string Language { get; set; } = "csharp";
    public string FixVersion { get; set; }
}

public class KubernetesWatcher
{
    public bool Enabled { get; set; }
    public string Namespace { get; set; }
    public List<PodConfig> Pods { get; set; } = new();
    public int CooldownMinutes { get; set; }
    public int MaxLogRequests { get; set; }
    public bool AutoApplyFixes { get; set; }
    public Git Git { get; set; }
}

public class Git
{
    public bool Commit { get; set; }
    public bool Push { get; set; }
    public string BranchName { get; set; }
}

public class BugReport
{
    public string ContainerSourcePrefix { get; set; }
    public string LocalServerBasePath { get; set; }
    public string LocalClientBasePath { get; set; }
    public string LocalBrBasePath { get; set; }
}

public class AzureDevOps
{
    public string Organization { get; set; }
    public string Project { get; set; }
    public string RepositoryName { get; set; }
    public string Pat { get; set; }
    public string TargetBranch { get; set; } = "main";
}

public class Slack
{
    public string Enabled { get; set; }
    public string Channel { get; set; }
    public string WebhookUrl { get; set; }
    public string UpdateUrl { get; set; }
    public string BotToken { get; set; }
}

public class Ngrok
{
    public bool Enabled { get; set; }
    public int Port { get; set; }
    public string FileName { get; set; }
    public string WorkingDirectory { get; set; }
}

