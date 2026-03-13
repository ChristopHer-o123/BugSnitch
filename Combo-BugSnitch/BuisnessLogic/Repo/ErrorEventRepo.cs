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
          const string sql = """                                                                                                                                     
              CREATE TABLE IF NOT EXISTS error_events (                                                                                                              
                  id              SERIAL PRIMARY KEY,                                                                                                                
                  error_hash      TEXT,                                                                                                                              
                  created_at      TIMESTAMP NOT NULL,                                                                                                                
                  log_snippet     TEXT NOT NULL,                                                                                                                     
                  jira_issue_key  TEXT,                                                                                                                              
                  pull_request_id INT,                                                                                                                               
                  status          INT NOT NULL,
                  SystemId        INT                                                                                                                    
              )                                                                                                                                                      
              """;                                                                                                                                                   
          await _connection.ExecuteAsync(sql);                                                                                                                       
      } 

    public async Task AddAsync(ErrorEvent errorEvent)
    {
        const string sql = """
            INSERT INTO error_events (error_hash, created_at, log_snippet, jira_issue_key, pull_request_id, status, SystemId)
            VALUES (@ErrorHash, @CreatedAt, @LogSnippet, @JiraIssueKey, @PullRequestId, @Status, @SystemId)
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
                   SystemId     AS SystemId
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
}


