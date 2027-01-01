namespace AgentFlowCode.Infrastructure.Notifications;

using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using AgentFlowCode.Application.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>Channels for people (configuration section "Notifications").</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Address of this UI, for the link to the run.</summary>
    public string? PublicUrl { get; set; }

    public Dictionary<string, NotificationChannel> Channels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A webhook when <see cref="UrlEnvVar"/> is set, otherwise e-mail.</summary>
public sealed class NotificationChannel
{
    /// <summary>NAME of the variable with the webhook address; whoever knows the address can post.</summary>
    public string? UrlEnvVar { get; set; }

    /// <summary>"text" for Slack, Mattermost and Google Chat, "teams" for a workflow of Microsoft Teams.</summary>
    public string Format { get; set; } = "text";

    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 587;

    public bool SmtpTls { get; set; } = true;

    public string? SmtpUser { get; set; }

    public string? SmtpPasswordEnvVar { get; set; }

    public string? From { get; set; }

    /// <summary>Receivers, separated by commas.</summary>
    public string? To { get; set; }
}

public sealed class Notifier(IHttpClientFactory http, IOptions<NotificationOptions> options, ILogger<Notifier> logger) : INotifier
{
    public const string HttpClientName = "Notifications";

    private readonly NotificationOptions options = options.Value;

    public IReadOnlyList<string> Channels => [.. this.options.Channels.Keys.Order(StringComparer.OrdinalIgnoreCase)];

    public async Task<string?> SendAsync(string channel, string title, string text, Guid taskId, CancellationToken cancellationToken)
    {
        if (!this.options.Channels.TryGetValue(channel, out var target))
        {
            return $"the server has no channel '{channel}'";
        }

        title = title.ReplaceLineEndings(" ");
        text = this.options.PublicUrl is { Length: > 0 } url ? $"{text}\n\n{url.TrimEnd('/')}/tasks/{taskId}" : text;
        try
        {
            return target.UrlEnvVar is { Length: > 0 }
                ? await this.PostAsync(target, title, text, cancellationToken)
                : await MailAsync(target, title, text, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or SmtpException or FormatException or UriFormatException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The text of the error could name the address, which is a secret.
            logger.LogWarning("Notification over channel {Channel} failed: {Error}", channel, e.GetType().Name);
            return "the channel did not take it";
        }
    }

    private async Task<string?> PostAsync(NotificationChannel target, string title, string text, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(Environment.GetEnvironmentVariable(target.UrlEnvVar!), UriKind.Absolute, out var address) || address.Scheme is not ("https" or "http"))
        {
            return $"the variable {target.UrlEnvVar} holds no address";
        }

        object body = target.Format.Equals("teams", StringComparison.OrdinalIgnoreCase)
            ? new Dictionary<string, object>
            {
                ["type"] = "message",
                ["attachments"] = new[]
                {
                    new
                    {
                        contentType = "application/vnd.microsoft.card.adaptive",
                        content = new
                        {
                            type = "AdaptiveCard",
                            version = "1.4",
                            body = new object[]
                            {
                                new { type = "TextBlock", text = title, weight = "Bolder", wrap = true },
                                new { type = "TextBlock", text, wrap = true },
                            },
                        },
                    },
                },
            }
            : new { text = $"{title}\n{text}" };
        using var content = JsonContent.Create(body);
        await content.LoadIntoBufferAsync(cancellationToken); // With a length; not every service takes a chunked body.
        using var response = await http.CreateClient(HttpClientName).PostAsync(address, content, cancellationToken);
        return response.IsSuccessStatusCode ? null : $"the channel answered {(int)response.StatusCode}";
    }

    private static async Task<string?> MailAsync(NotificationChannel target, string title, string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(target.SmtpHost) || string.IsNullOrWhiteSpace(target.From) || string.IsNullOrWhiteSpace(target.To))
        {
            return "the channel needs UrlEnvVar, or SmtpHost, From and To";
        }

        using var client = new SmtpClient(target.SmtpHost, target.SmtpPort) { EnableSsl = target.SmtpTls };
        if (target.SmtpUser is { Length: > 0 })
        {
            client.Credentials = new NetworkCredential(target.SmtpUser, Environment.GetEnvironmentVariable(target.SmtpPasswordEnvVar ?? string.Empty));
        }

        using var mail = new MailMessage(target.From, target.To, $"AgentFlowCode: {title}", text);
        await client.SendMailAsync(mail, cancellationToken);
        return null;
    }
}
