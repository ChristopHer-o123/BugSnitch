using System.Data;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Dapper;

namespace Combo_BugSnitch.BuisnessLogic.Repo;

public interface IErrorEventRepo
{
    Task EnsureTableAsync();
    Task AddAsync(ErrorEvent errorEvent);
    Task UpdateAsync(ErrorEvent errorEvent);
    Task<ErrorEvent?> GetByIdAsync(int id);
    Task<bool> ErrorSlipAlreadyExits(string logSnippet);
    Task IncrementOccurrenceAsync(string logSnippet);
}


public class ErrorEventRepo : IErrorEventRepo
{
    private readonly IDbConnection _connection;

    public ErrorEventRepo(IDbConnection connection)
    {
        _connection = connection;
    }
      public async Task EnsureTableAsync()
      {
          await _connection.ExecuteAsync("""
              CREATE TABLE IF NOT EXISTS error_events (
                  id              SERIAL PRIMARY KEY,
                  error_hash      TEXT,
                  created_at      TIMESTAMP NOT NULL,
                  log_snippet     TEXT NOT NULL,
                  jira_issue_key  TEXT,
                  pull_request_id TEXT,
                  status          INT NOT NULL,
                  systemid        INT,
                  criticallevel   TEXT,
                  summary         TEXT,
                  fixes           INT
              )
              """);

          await _connection.ExecuteAsync("""
              ALTER TABLE error_events
                  ADD COLUMN IF NOT EXISTS systemid      INT,
                  ADD COLUMN IF NOT EXISTS criticallevel TEXT,
                  ADD COLUMN IF NOT EXISTS summary       TEXT,
                  ADD COLUMN IF NOT EXISTS fixes         INT,
                  ADD COLUMN IF NOT EXISTS header        TEXT,
                  ADD COLUMN IF NOT EXISTS description   TEXT,
                  ADD COLUMN IF NOT EXISTS not_solveable     BOOLEAN NOT NULL DEFAULT FALSE,
                  ADD COLUMN IF NOT EXISTS occurrence_count  INT NOT NULL DEFAULT 1
              """);

          await _connection.ExecuteAsync("""
              ALTER TABLE error_events
                  ALTER COLUMN pull_request_id TYPE TEXT USING pull_request_id::TEXT
              """);
      }

    public async Task AddAsync(ErrorEvent errorEvent)
    {
        const string sql = """
            INSERT INTO error_events (error_hash, created_at, log_snippet, jira_issue_key, pull_request_id, status, systemid, criticallevel, header, summary, description, fixes, not_solveable, occurrence_count)
            VALUES (@ErrorHash, @CreatedAt, @LogSnippet, @JiraIssueKey, @PullRequestId, @Status, @SystemId, @CriticalLevel, @Header, @Summary, @Description, @Fixes, @NotSolveable, @OccurrenceCount)
            RETURNING id
            """;

        errorEvent.Id = await _connection.ExecuteScalarAsync<int>(sql, errorEvent);
    }

    public async Task UpdateAsync(ErrorEvent errorEvent)
    {
        const string sql = """
            UPDATE error_events
            SET error_hash     = @ErrorHash,
                log_snippet    = @LogSnippet,
                jira_issue_key = @JiraIssueKey,
                pull_request_id = @PullRequestId,
                status         = @Status
            WHERE id = @Id
            """;

        await _connection.ExecuteAsync(sql, errorEvent);
    }

    public async Task<ErrorEvent?> GetByIdAsync(int id)
    {
        const string sql = """
            SELECT id          AS Id,
                   error_hash  AS ErrorHash,
                   created_at  AS CreatedAt,
                   log_snippet AS LogSnippet,
                   jira_issue_key  AS JiraIssueKey,
                   pull_request_id AS PullRequestId,
                   status      AS Status,
                   systemid      AS SystemId,
                   criticallevel AS CriticalLevel,
                   header        AS Header,
                   summary       AS Summary,
                   description   AS Description,
                   fixes            AS Fixes,
                   not_solveable    AS NotSolveable,
                   occurrence_count AS OccurrenceCount
            FROM error_events
            WHERE id = @Id
            """;
        return await _connection.QuerySingleOrDefaultAsync<ErrorEvent>(sql, new { Id = id });
    }
    
    public async Task<bool> ErrorSlipAlreadyExits(string logSnippet)
    {
        const string sql = """
                           SELECT EXISTS(SELECT * FROM error_events WHERE log_snippet = @LogSnippet AND Status = @Open OR status = @Ignored)
                           """;
        return await _connection.QuerySingleOrDefaultAsync<bool>(sql, new { LogSnippet = logSnippet, Open = (int)ErrorEventStatus.Open, Ignored = (int)ErrorEventStatus.Ignored });
    }

    public async Task IncrementOccurrenceAsync(string logSnippet)
    {
        const string sql = """
                           UPDATE error_events
                           SET occurrence_count = occurrence_count + 1
                           WHERE log_snippet = @LogSnippet
                             AND (status = @Open OR status = @Ignored)
                           """;
        await _connection.ExecuteAsync(sql, new { LogSnippet = logSnippet, Open = (int)ErrorEventStatus.Open, Ignored = (int)ErrorEventStatus.Ignored });
    }
}


