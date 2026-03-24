using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Combo_BugSnitch.BuisnessLogic.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class ClaudeCodeFixService : IClaudeCodeFixService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _config;
    private readonly Config config;
    private readonly ILogger<ClaudeCodeFixService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ClaudeCodeFixService(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<ClaudeCodeFixService> logger, Config config1)
    {
        _httpClient = httpClientFactory.CreateClient("Anthropic");
        _config = config;
        _logger = logger;
        this.config = config1;
    }

    public async Task<ClaudeAnalysis> AnalyzeAsync(string errorLog, Dictionary<string, string> fileContents)
    {
        if (config.Anthropic.UseMock)
        {
            _logger.LogInformation("Anthropic:UseMock is enabled — returning mock analysis.");
            return BuildMockAnalysis();
        }

        var model = config.Anthropic.Model;

        var filesSection = fileContents.Count > 0
            ? string.Join("\n\n", fileContents.Select(kv =>
                $"### {kv.Key}\n```csharp\n{kv.Value}\n```"))
            : "(No source files could be resolved.)";

        var prompt = $$"""
            You are a software bug analyst. Analyze the following exception and source files, then respond with ONLY valid JSON — no markdown, no explanation outside the JSON.

            ## Exception Log
            ```
            {{errorLog}}
            ```

            ## Source Files
            {{filesSection}}

            ## Required JSON Response Format
            {
              "header": "Concise Jira ticket title, max 80 chars, e.g. 'NullReferenceException in CheckoutService.ProcessPayment'",
              "summary": "One sentence describing the root cause",
              "description": "Structured Jira ticket body with these sections:\nWhat happened: <what the exception is and where>\nRoot cause: <why it occurs>\nAffected file(s): <file:line references>\nSuggested fix: <what needs to change>",
              "criticalLevel": "How critical is this bug? low, medium, high, or critical.",
              "fixes": [
                {
                  "filePath": "path/to/File.cs",
                  "explanation": "What is wrong and why this fix works",
                  "patches": [
                    {
                      "oldCode": "exact existing code to replace",
                      "newCode": "replacement code"
                    }
                  ]
                }
              ]
            }
            """;

        var requestBody = new
        {
            model,
            max_tokens = 4096,
            messages = new[]
            {
                new { role = "user", content = prompt }
            }
        };

        var json = JsonSerializer.Serialize(requestBody, JsonOptions);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _httpClient.PostAsync("messages", content);
        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Anthropic API error {Status}: {Body}", response.StatusCode, responseBody);
            throw new HttpRequestException($"Anthropic API returned {response.StatusCode}: {responseBody}");
        }

        using var doc = JsonDocument.Parse(responseBody);
        var text = doc.RootElement
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString() ?? string.Empty;
        
        return ParseAnalysis(text);
    }

    private static ClaudeAnalysis BuildMockAnalysis() => new()
    {
        Header = "InvalidOperationException in GetAdvertisement.Handle — missing advert row",
        Summary = "InvalidOperationException thrown by Dapper's QueryFirstAsync when no RentalAdvert " +
                  "row matches the given PropertyObjectId and a non-expired ExpirationDate. " +
                  "QueryFirstAsync throws if the result set is empty; the caller in Handle then " +
                  "dereferences the result unconditionally, crashing at line 107.",
        Description = "What happened: Dapper's QueryFirstAsync threw InvalidOperationException because no row was found.\n" +
                      "Root cause: QueryFirstAsync requires at least one result; the advert row is missing or expired.\n" +
                      "Affected file(s): /src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs:107\n" +
                      "Suggested fix: Switch to QueryFirstOrDefaultAsync and add a null guard before accessing the result.",
        Fixes =
        [
            new FileFix
            {
                FilePath = "/src/Combo.Api/Features/PropertyObject/Advertisement/Queries/GetAdvertisement.cs",
                Explanation = "Switch QueryFirstAsync to QueryFirstOrDefaultAsync so that a missing " +
                              "advert returns null instead of throwing. Then guard in Handle: if the " +
                              "advert is null return a 404 result before any property access.",
                Patches =
                [
                    new CodePatch
                    {
                        OldCode = "return await _Connection.QueryFirstAsync<Advert>(@\"",
                        NewCode = "return await _Connection.QueryFirstOrDefaultAsync<Advert>(@\""
                    },
                    new CodePatch
                    {
                        OldCode =
                            """
			Result result = new Result
			{
				Advert = await GetPropertyObject(request)
			};

			if (result.Advert.ShowLogoAndBrandInAdvert)
""",
                        NewCode =
                            """
			Result result = new Result
			{
				Advert = await GetPropertyObject(request)
			};

			if (result.Advert is null)
				return new NotFoundObjectResult(new { error = $"No active advertisement found for PropertyObjectId {request.PropertyObjectId}." });

			if (result.Advert.ShowLogoAndBrandInAdvert)
"""
                    }
                ]
            }
        ]
    };

    private static string SanitizeJson(string json)
    {
        var sb = new System.Text.StringBuilder(json.Length);
        var inString = false;
        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];
            if (c == '"' && (i == 0 || json[i - 1] != '\\'))
                inString = !inString;

            if (inString && c < 0x20)
            {
                sb.Append(c switch
                {
                    '\t' => "\\t",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    _    => $"\\u{(int)c:x4}"
                });
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    private ClaudeAnalysis ParseAnalysis(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');

        if (start < 0 || end < 0 || end <= start)
        {
            _logger.LogWarning("Could not locate JSON object in Claude response. Raw: {Text}", text);
            return new ClaudeAnalysis { Summary = "Could not parse Claude response." };
        }

        var jsonSlice = SanitizeJson(text[start..(end + 1)]);

        try
        {
            return JsonSerializer.Deserialize<ClaudeAnalysis>(jsonSlice, JsonOptions)
                   ?? new ClaudeAnalysis { Summary = "Empty response from Claude." };
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to deserialize Claude analysis JSON: {Json}", jsonSlice);
            return new ClaudeAnalysis { Summary = "Failed to deserialize Claude response." };
        }
    }
}

public interface IClaudeCodeFixService
{
    Task<ClaudeAnalysis> AnalyzeAsync(string errorLog, Dictionary<string, string> fileContents);
}