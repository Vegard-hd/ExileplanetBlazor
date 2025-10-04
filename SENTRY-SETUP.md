# Sentry Setup Guide

## 1. Install the Sentry Package

Run this command in your project directory:

```bash
dotnet add package Sentry.AspNetCore
```

## 2. Get Your Sentry DSN

1. Log in to your [Sentry account](https://sentry.io/)
2. Create a new project (select "ASP.NET Core")
3. Copy your **DSN** (looks like: `https://examplePublicKey@o0.ingest.sentry.io/0`)

## 3. Configure Sentry in Dokploy

Add this environment variable in **Dokploy → Environment**:

```bash
Sentry__Dsn=https://your_actual_dsn_here@o0.ingest.sentry.io/0
```

⚠️ **Important**: Use double underscores (`__`) for nested configuration in environment variables.

## 4. Test Sentry Integration

### Option A: Trigger a Test Error in Code

Add this temporary endpoint to `Program.cs` (before `app.Run()`):

```csharp
// TEST ENDPOINT - Remove after verifying Sentry works
app.MapGet("/sentry-test", () =>
{
    throw new Exception("This is a test error for Sentry!");
});
```

Then visit: `https://exileplanet.com/sentry-test`

### Option B: Use Sentry CLI

```bash
# Install Sentry CLI
dotnet tool install -g sentry-cli

# Send test event
sentry-cli send-event -m "Test from ExilePlanet Blazor"
```

## 5. Verify in Sentry Dashboard

1. Go to **Sentry Dashboard → Issues**
2. You should see your test error appear within seconds
3. Click on it to see stack trace, breadcrumbs, and environment details

## 6. Configuration Options Explained

```csharp
options.Dsn = builder.Configuration["Sentry:Dsn"];
// Your project's unique DSN from Sentry

options.Environment = builder.Environment.EnvironmentName;
// Tags events as "Production", "Development", etc.

options.TracesSampleRate = builder.Environment.IsProduction() ? 0.2 : 1.0;
// Samples 20% of transactions in production (saves quota), 100% in dev

options.Debug = builder.Environment.IsDevelopment();
// Enables verbose logging in development

options.SendDefaultPii = false;
// Disables sending personally identifiable information (GDPR compliant)

options.AttachStacktrace = true;
// Includes full stack trace with every error

options.MinimumBreadcrumbLevel = LogLevel.Information;
// Captures breadcrumbs (user actions) at Info level and above

options.MinimumEventLevel = LogLevel.Warning;
// Only sends Warning/Error/Critical events to Sentry
```

## 7. Advanced: Custom Logging

### Log Custom Events

```csharp
// In any controller or service
public class DirectusClient : IDirectusClient
{
    private readonly ILogger<DirectusClient> _logger;

    public DirectusClient(ILogger<DirectusClient> logger)
    {
        _logger = logger;
    }

    public async Task<bool> SubmitContactQuery(...)
    {
        try
        {
            // ...existing code...
            return true;
        }
        catch (Exception ex)
        {
            // This will automatically be sent to Sentry
            _logger.LogError(ex, "Failed to submit contact query for {Email}", email);
            return false;
        }
    }
}
```

### Add Custom Context

```csharp
SentrySdk.ConfigureScope(scope =>
{
    scope.SetTag("feature", "contact-form");
    scope.SetExtra("submission-count", 42);
    scope.User = new Sentry.User
    {
        Email = "user@example.com" // Only if SendDefaultPii = true
    };
});
```

## 8. Monitor Performance (Optional)

Enable performance monitoring for slow pages:

```csharp
// In Program.cs, update Sentry config:
builder.WebHost.UseSentry(options =>
{
    // ...existing options...

    options.TracesSampleRate = 0.2; // Sample 20% of requests
    options.ProfilesSampleRate = 0.2; // Profile 20% of sampled transactions
});
```

## 9. Filter Sensitive Data

Add custom filters to prevent logging sensitive info:

```csharp
builder.WebHost.UseSentry(options =>
{
    // ...existing options...

    options.BeforeSend = @event =>
    {
        // Don't send 404 errors to Sentry
        if (@event.Exception?.GetType() == typeof(FileNotFoundException))
        {
            return null;
        }

        // Redact sensitive data
        if (@event.Request?.Cookies != null)
        {
            @event.Request.Cookies.Clear();
        }

        return @event;
    };
});
```

## 10. Sentry Alerts

Set up alerts in Sentry Dashboard:

1. **Project Settings → Alerts**
2. Create alert for:
   - First time an error occurs
   - Error happens more than 10 times in 1 hour
   - Performance regression detected

## 11. Best Practices

✅ **Do:**

- Set appropriate sample rates to avoid quota overuse
- Tag events with `feature` or `category` for easier filtering
- Use structured logging (`_logger.LogError(ex, "Message {Param}", value)`)
- Monitor Sentry quota usage regularly

❌ **Don't:**

- Send PII (personally identifiable information) without user consent
- Log every single request (use sampling)
- Commit Sentry DSN to git (use environment variables)
- Ignore Sentry alerts (set up Slack/email notifications)

## 12. Troubleshooting

### Sentry not receiving events?

1. **Check DSN is set correctly** in Dokploy environment variables
2. **Verify network access** - Sentry requires outbound HTTPS to `*.sentry.io`
3. **Check logs** for Sentry initialization errors
4. **Test locally** with development DSN first

### Too many events?

```csharp
// Increase minimum event level
options.MinimumEventLevel = LogLevel.Error; // Only errors and critical

// Lower sample rate
options.TracesSampleRate = 0.1; // 10% sampling
```

### Missing context?

```csharp
// Enable request body capture
options.MaxRequestBodySize = RequestSize.Medium;

// Add more breadcrumbs
options.MinimumBreadcrumbLevel = LogLevel.Debug;
```

## 13. Remove Test Endpoint

After verifying Sentry works, **remove** the `/sentry-test` endpoint from `Program.cs`.

## 14. Monitor Your Quota

- Free tier: **5,000 errors/month**
- Check usage: **Sentry Dashboard → Settings → Subscription**
- Set up quota alerts to avoid overages

---

Your Sentry integration is now complete! 🎉
