using System;
using System.Net.Http;
using System.Threading.Tasks;
using Emby.Xtream.Plugin.Api;

namespace Emby.Xtream.Plugin.Tests
{
    internal static partial class Program
    {
        private static Task ConnectionTestUsesEnteredUserAgentAsync()
        {
            const string url = "https://provider.invalid/xc/";
            const string agent = "VLC/3.0.21 LibVLC/3.0.21";
            using var entered = XtreamTunerApi.CreateConnectionTestRequest(url, "demo&test", "password#test", " " + agent + " ", "Saved/1");
            Assert(entered.Method == HttpMethod.Get && entered.RequestUri.AbsolutePath == "/xc/player_api.php" &&
                entered.RequestUri.Query.Contains("username=demo%26test&password=password%23test"),
                "connection test must use the account endpoint and encode credentials");
            Assert(string.Join(" ", entered.Headers.GetValues("User-Agent")) == agent,
                "an entered value must be used instead of the saved one");
            using var blank = XtreamTunerApi.CreateConnectionTestRequest(url, "u", "p", "", "Saved/1");
            Assert(!blank.Headers.Contains("User-Agent"), "explicit blank must test without an override");
            using var omitted = XtreamTunerApi.CreateConnectionTestRequest(url, "u", "p", null, "Saved/1");
            Assert(string.Join(" ", omitted.Headers.GetValues("User-Agent")) == "Saved/1", "omitted field must use saved value");
            return Task.CompletedTask;
        }

        private static Task ConnectionTestRejectsInvalidUserAgentAsync()
        {
            try
            {
                using var _ = XtreamTunerApi.CreateConnectionTestRequest(
                    "https://provider.invalid", "u", "p", "Invalid\r\nHeader: value", null);
            }
            catch (ArgumentException error)
            {
                Assert(error.Message == "User-Agent cannot contain control characters.",
                    "error must explain the problem without echoing input");
                return Task.CompletedTask;
            }
            throw new InvalidOperationException("invalid User-Agent must be rejected before sending any test request");
        }
    }
}
