using Customer.Authentication;
using Customer.Authentication.Desktop;
using Customer.Authentication.Examples;

namespace WinFormsSample
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            ApplicationConfiguration.Initialize();
            string? ClientId = Environment.GetEnvironmentVariable("CUSTOMER_AUTH_CLIENT_ID");
            if (string.IsNullOrWhiteSpace(ClientId))
            {
                MessageBox.Show("Set CUSTOMER_AUTH_CLIENT_ID to the public client ID approved by MCS or XTR.", "Startup configuration");
                return;
            }
            if (!Enum.TryParse(Environment.GetEnvironmentVariable("CUSTOMER_AUTH_PROVIDER"), out CustomerProvider Provider)
                || Provider is not (CustomerProvider.MCS or CustomerProvider.XTR))
            {
                MessageBox.Show("Set CUSTOMER_AUTH_PROVIDER to MCS or XTR.", "Startup configuration");
                return;
            }
            CustomerAuthenticationOptions Options = new CustomerAuthenticationOptions
            {
                Provider = Provider,
                ClientId = ClientId
            };
            CombinedSample.Configure(Options, Environment.GetEnvironmentVariable("CUSTOMER_AUTH_ENABLE_VALUATION"));
            using ConnectionForm Window = new ConnectionForm(Options);
            Application.Run(Window);
        }
    }

    internal sealed class ConnectionForm : Form
    {
        private readonly DesktopAuthenticationClient Authentication;
        private readonly HttpClient Http;
        private readonly CustomerApiClient Api;
        private readonly Label Status;
        private readonly CustomerApiClient? Valuation;
        private readonly ComboBox Organizations;
        private readonly FlowLayoutPanel Actions;
        private CancellationTokenSource? Pending;
        private bool CloseWhenIdle;

        public ConnectionForm(CustomerAuthenticationOptions options)
        {
            Authentication = new DesktopAuthenticationClient(options);
            Http = CustomerApiClient.CreateHttpClient();
            Api = new CustomerApiClient(Http, options, Authentication);
            Text = options.Provider + " customer connection";
            Width = 720;
            Height = 450;
            Valuation = options.GetResources().Contains(CombinedSample.ValuationResource)
                ? new CustomerApiClient(Http, options, Authentication, CombinedSample.ValuationResource) : null;
            Organizations = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 350, DisplayMember = nameof(CustomerOrganization.OrganizationName) };
            Status = new Label { Text = "Sign in using your system browser.", AutoSize = false, Dock = DockStyle.Fill, Padding = new Padding(16) };
            Actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12) };
            AddAction("Sign in", async Cancellation =>
            {
                if (Authentication.Session is not null)
                {
                    await Authentication.GetAccessTokenAsync(Cancellation);
                }
                DesktopSession Session = Authentication.Session ?? await Authentication.LoginAsync(Cancellation);
                Status.Text = "Connected as " + (Session.User.Identity?.Name ?? "customer") + ".\nConnection ends: " + Session.SessionExpiresAt.ToLocalTime();
            });
            AddAction("Read profile", async Cancellation =>
            {
                CustomerProfile Profile = await Api.GetMeAsync(Cancellation);
                Status.Text = Profile.DisplayName ?? Profile.Subject;
            });
            AddAction("Organizations", async Cancellation =>
            {
                CustomerOrganization[] Available = await CombinedSample.LoadOrganizationsAsync(Api, Cancellation);
                Organizations.Items.Clear();
                Organizations.Items.AddRange(Available);
                Organizations.SelectedIndex = -1;
                Status.Text = string.Join(Environment.NewLine, Available.Select(Item => Item.OrganizationName));
            });
            if (Valuation is not null)
            {
                Actions.Controls.Add(Organizations);
                AddAction("Run Valuation reads", async Cancellation =>
                {
                    Guid OrganizationId = (Organizations.SelectedItem as CustomerOrganization)?.OrganizationId ?? Guid.Empty;
                    Status.Text = await CombinedSample.ReadValuationAsync(Valuation, OrganizationId, Cancellation);
                });
            }
            AddAction("Sign out locally", async Cancellation =>
            {
                await Authentication.SignOutAsync(Cancellation);
                Organizations.Items.Clear();
                Status.Text = "Local session cleared. The provider connection was not revoked.";
            });
            AddAction("Revoke connection", async Cancellation =>
            {
                await Authentication.DisconnectAsync(Cancellation);
                Organizations.Items.Clear();
                Status.Text = "Remote connection revoked.";
            });
            Button Cancel = new Button { Text = "Cancel", Dock = DockStyle.Bottom, Height = 34 };
            Cancel.Click += (_, _) => Pending?.Cancel();
            Controls.Add(Status);
            Controls.Add(Actions);
            Controls.Add(Cancel);
            FormClosing += (_, Event) =>
            {
                if (Pending is not null)
                {
                    CloseWhenIdle = true;
                    Pending.Cancel();
                    Event.Cancel = true;
                }
            };
        }

        private void AddAction(string text, Func<CancellationToken, Task> action)
        {
            Button Button = new Button { Text = text, AutoSize = true };
            Button.Click += async (_, _) =>
            {
                using CancellationTokenSource Cancellation = new CancellationTokenSource();
                Pending = Cancellation;
                Actions.Enabled = false;
                Status.Text = "Working…";
                try
                {
                    await action(Cancellation.Token);
                }
                catch (OperationCanceledException) when (!Cancellation.IsCancellationRequested)
                {
                    Status.Text = "The request timed out. Check your network connection and try again.";
                }
                catch (OperationCanceledException)
                {
                    Status.Text = "Cancelled.";
                }
                catch (CustomerAuthenticationException Failure)
                {
                    Status.Text = Failure.Message;
                }
                catch (System.Text.Json.JsonException)
                {
                    Status.Text = "The API returned an invalid JSON response.";
                }
                catch (HttpRequestException Failure) when (Failure.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Status.Text = "Authentication rejected (HTTP 401). Sign in again to reconnect.";
                }
                catch (HttpRequestException Failure) when (Failure.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    Status.Text = "Access denied (HTTP 403). Check the application's approved permissions and organization access.";
                }
                catch (HttpRequestException Failure) when (Failure.StatusCode is null)
                {
                    Status.Text = "The service could not be reached. Check your network connection and try again.";
                }
                catch (HttpRequestException Failure)
                {
                    Status.Text = $"The service returned HTTP {(int)Failure.StatusCode!.Value}. Try again later.";
                }
                finally
                {
                    Pending = null;
                    Actions.Enabled = true;
                    if (CloseWhenIdle)
                    {
                        Close();
                    }
                }
            };
            Actions.Controls.Add(Button);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Authentication.Dispose();
                Http.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
