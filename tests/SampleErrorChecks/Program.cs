using System.Net;
using System.Reflection;
using Customer.Authentication;

namespace ErrorMessageChecks
{
    internal static class Program
    {
        private static int Checks;

        [STAThread]
        private static void Main()
        {
            foreach (string Scenario in new[] { "success", "401", "403", "500", "network", "timeout" })
            {
                RunComponentAsync(typeof(ServerProfile), "LoadProfileAsync", Scenario).GetAwaiter().GetResult();
                RunComponentAsync(typeof(WasmProfile), "ReadProfileAsync", Scenario).GetAwaiter().GetResult();
                RunDesktop(Scenario);
            }
            RunDesktopCancellation();
            Checks += CombinedSampleChecks.RunAsync().GetAwaiter().GetResult();
            Console.WriteLine($"PASS {Checks} actual compiled sample error/success checks; no external requests.");
        }

        private static CustomerAuthenticationOptions CreateOptions()
        {
            return new CustomerAuthenticationOptions
            {
                Provider = CustomerProvider.XTR,
                ClientId = "error-fixture",
                ApiBaseAddress = new Uri("https://api.example.test/")
            };
        }

        private static async Task RunComponentAsync(Type componentType, string methodName, string scenario)
        {
            using HttpClient Http = new HttpClient(new FixtureHandler(scenario));
            CustomerApiClient Api = new CustomerApiClient(Http, CreateOptions(), new FixtureTokens());
            object Component = Activator.CreateInstance(componentType)!;
            componentType.GetProperty("Api", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Component, Api);
            Task Operation = (Task)componentType.GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, null)!;
            await Operation;
            string Message = (string)componentType.GetField("Message", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component)!;
            VerifyMessage(componentType.Name, scenario, Message);
        }

        private static void RunDesktop(string scenario)
        {
            using WinFormsSample.ConnectionForm Form = new WinFormsSample.ConnectionForm(CreateOptions());
            using HttpClient Http = new HttpClient(new FixtureHandler(scenario));
            CustomerApiClient Api = new CustomerApiClient(Http, CreateOptions(), new FixtureTokens());
            Func<CancellationToken, Task> Action = async Cancellation =>
            {
                CustomerProfile Profile = await Api.GetMeAsync(Cancellation);
                GetStatus(Form).Text = Profile.DisplayName;
            };
            InvokeDesktopAction(Form, Action);
            VerifyMessage("Desktop", scenario, GetStatus(Form).Text);
        }

        private static void RunDesktopCancellation()
        {
            using WinFormsSample.ConnectionForm Form = new WinFormsSample.ConnectionForm(CreateOptions());
            InvokeDesktopAction(Form, Cancellation =>
            {
                CancellationTokenSource Pending = (CancellationTokenSource)typeof(WinFormsSample.ConnectionForm)
                    .GetField("Pending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Form)!;
                Pending.Cancel();
                return Task.FromCanceled(Cancellation);
            });
            if (GetStatus(Form).Text != "Cancelled.")
            {
                throw new InvalidOperationException("Explicit desktop cancellation was misreported.");
            }
            Checks++;
        }

        private static Label GetStatus(WinFormsSample.ConnectionForm form)
        {
            return (Label)typeof(WinFormsSample.ConnectionForm).GetField("Status", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
        }

        private static void InvokeDesktopAction(WinFormsSample.ConnectionForm form, Func<CancellationToken, Task> action)
        {
            typeof(WinFormsSample.ConnectionForm).GetMethod("AddAction", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, new object[] { "Fixture request", action });
            FlowLayoutPanel Actions = (FlowLayoutPanel)typeof(WinFormsSample.ConnectionForm)
                .GetField("Actions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            Button Button = (Button)Actions.Controls[Actions.Controls.Count - 1];
            // Execute the sample's real async click handler without showing a desktop window.
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Button, new object[] { EventArgs.Empty });
        }

        private static void VerifyMessage(string platform, string scenario, string message)
        {
            string Expected = scenario switch
            {
                "success" => "Fixture Customer",
                "401" => "Authentication rejected (HTTP 401)",
                "403" => "Access denied (HTTP 403)",
                "500" => "HTTP 500",
                "network" => "could not",
                "timeout" => "timed out",
                _ => throw new InvalidOperationException()
            };
            if (!message.Contains(Expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{platform} {scenario}: unexpected message '{message}'.");
            }
            if (scenario == "network" && message.Contains("HTTP", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Transport failure was incorrectly assigned an HTTP response.");
            }
            Checks++;
            Console.WriteLine($"PASS {platform}: {scenario}");
        }
    }

    internal sealed class FixtureTokens : ICustomerTokenProvider
    {
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult("synthetic-fixture-token");
        }
    }

    internal sealed class FixtureHandler : HttpMessageHandler
    {
        private readonly string Scenario;

        public FixtureHandler(string scenario)
        {
            Scenario = scenario;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host != "api.example.test")
            {
                throw new InvalidOperationException("Unexpected fixture destination.");
            }
            if (Scenario == "network")
            {
                return Task.FromException<HttpResponseMessage>(new HttpRequestException("Synthetic transport failure"));
            }
            if (Scenario == "timeout")
            {
                return Task.FromException<HttpResponseMessage>(new TaskCanceledException("Synthetic timeout"));
            }
            HttpStatusCode Status = Scenario == "success" ? HttpStatusCode.OK : (HttpStatusCode)int.Parse(Scenario);
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent("{\"subject\":\"fixture-customer\",\"displayName\":\"Fixture Customer\"}", System.Text.Encoding.UTF8, "application/json")
            });
        }
    }
}
