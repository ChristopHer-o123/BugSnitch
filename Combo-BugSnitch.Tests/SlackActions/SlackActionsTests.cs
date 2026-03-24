// using System.Net;
// using System.Text.Json;
// using Combo_BugSnitch.BuisnessLogic.Global;
// using Combo_BugSnitch.BuisnessLogic.Model;
// using NSubstitute;
// using Xunit;
// using Xunit.Abstractions;
//
// namespace Combo_BugSnitch.Tests.SlackActions;
//
// public class SlackActionsTests(SlackActionsApiFactory factory, ITestOutputHelper output)
//     : IClassFixture<SlackActionsApiFactory>
// {
//     private static readonly ErrorEvent FakeEvent = new()
//     {
//         Id            = 1,
//         Header        = "InvalidOperationException in GetAdvertisement.Handle",
//         Summary       = "QueryFirstAsync throws when no advert row is found.",
//         Description   = "What happened: no row found.\nRoot cause: missing advert.\nAffected: GetAdvertisement.cs:107",
//         CriticalLevel = "high",
//         LogSnippet    = "fail: System.InvalidOperationException: Sequence contains no elements",
//         PullRequestId = "bugfix/ai-20240101-120000",
//         Status        = ErrorEventStatus.Open,
//         CreatedAt     = new DateTime(2024, 1, 1, 12, 0, 0),
//         Fixes         = 1
//     };
//
//     private static FormUrlEncodedContent BuildPayload(string actionId, string value,
//         string responseUrl = "https://hooks.slack.com/fake-response") =>
//         new(new[]
//         {
//             new KeyValuePair<string, string>("payload",
//                 JsonSerializer.Serialize(new
//                 {
//                     actions      = new[] { new { action_id = actionId, value } },
//                     response_url = responseUrl,
//                     container    = new { channel_id = "C123", message_ts = "123.456" }
//                 }))
//         });
//
//     private void ResetMocks()
//     {
//         factory.Repo.ClearReceivedCalls();
//         factory.Slack.ClearReceivedCalls();
//         factory.Git.ClearReceivedCalls();
//         factory.Jira.ClearReceivedCalls();
//     }
//
//     // -----------------------------------------------------------------------
//
//     [Fact]
//     public async Task HandleAction_EventFound_ChecksOutPushesAndClosesEvent()
//     {
//         ResetMocks();
//         factory.Repo.GetByIdAsync(1).Returns(FakeEvent);
//         factory.Git.Push(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<BugAnalysisResult>())
//                    .Returns("https://dev.azure.com/seweb/Combo/_git/Combo.api/pullrequest/42");
//
//         var client   = factory.CreateClient();
//         var response = await client.PostAsync("/slack/actions", BuildPayload("handle_error_event", "1"));
//
//         output.WriteLine($"Status: {response.StatusCode}");
//         output.WriteLine($"Body:   {await response.Content.ReadAsStringAsync()}");
//
//         Assert.Equal(HttpStatusCode.OK, response.StatusCode);
//
//         factory.Git.Received(1).Checkout(Arg.Any<string>(), Arg.Any<string>());
//         await factory.Git.Received(1).Push(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<BugAnalysisResult>());
//         await factory.Repo.Received(1).UpdateAsync(Arg.Is<ErrorEvent>(e => e.Status == ErrorEventStatus.Closed));
//         await factory.Slack.Received(1).ReplaceMessageAsync(
//             Arg.Any<string>(),
//             Arg.Do<string>(msg =>
//             {
//                 output.WriteLine("");
//                 output.WriteLine("=== Slack success message ===");
//                 output.WriteLine(msg);
//             }));
//     }
//
//     [Fact]
//     public async Task IgnoreAction_EventFound_MarksIgnoredAndNotifiesSlack()
//     {
//         ResetMocks();
//         factory.Repo.GetByIdAsync(1).Returns(FakeEvent);
//
//         var client   = factory.CreateClient();
//         var response = await client.PostAsync("/slack/actions", BuildPayload("ignore_error_event", "1"));
//
//         output.WriteLine($"Status: {response.StatusCode}");
//         output.WriteLine($"Body:   {await response.Content.ReadAsStringAsync()}");
//
//         Assert.Equal(HttpStatusCode.OK, response.StatusCode);
//
//         await factory.Repo.Received(1).UpdateAsync(Arg.Is<ErrorEvent>(e => e.Status == ErrorEventStatus.Ignored));
//         await factory.Slack.Received(1).ReplaceMessageAsync(
//             Arg.Any<string>(),
//             Arg.Do<string>(msg =>
//             {
//                 output.WriteLine("");
//                 output.WriteLine("=== Slack ignored message ===");
//                 output.WriteLine(msg);
//             }));
//
//         await factory.Git.DidNotReceive().Push(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<BugAnalysisResult>());
//     }
//
//     [Fact]
//     public async Task HandleAction_EventNotFound_Returns400AndNotifiesSlack()
//     {
//         ResetMocks();
//         factory.Repo.GetByIdAsync(999).Returns((ErrorEvent?)null);
//
//         var client   = factory.CreateClient();
//         var response = await client.PostAsync("/slack/actions", BuildPayload("handle_error_event", "999"));
//
//         output.WriteLine($"Status: {response.StatusCode}");
//         output.WriteLine($"Body:   {await response.Content.ReadAsStringAsync()}");
//
//         Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
//
//         await factory.Slack.Received(1).ReplaceMessageAsync(
//             Arg.Any<string>(),
//             Arg.Do<string>(msg =>
//             {
//                 output.WriteLine("");
//                 output.WriteLine("=== Slack not-found message ===");
//                 output.WriteLine(msg);
//             }));
//     }
// }
