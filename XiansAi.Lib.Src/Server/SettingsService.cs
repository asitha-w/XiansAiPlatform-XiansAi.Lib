using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;

namespace Server;


public class ServerSettings
{
    public required string FlowServerUrl { get; set; }
    public required string FlowServerNamespace { get; set; }
    public string? FlowServerCertBase64 { get; set; }
    public string? FlowServerPrivateKeyBase64 { get; set; }
    public string? FlowServerRootCACertBase64 { get; set; }  // CA certificate for server validation
    public string? FlowServerDomain { get; set; }  // TLS domain for SNI
    public required string ApiKey { get; set; }
    public required string? ProviderName { get; set; }
    public required string ModelName { get; set; }
    public Dictionary<string, string>? AdditionalConfig { get; set; }
    public string? BaseUrl { get; set; }

}

public static class SettingsService
{
    private static readonly ILogger _logger = Globals.LogFactory.CreateLogger<ServerSettings>();
    private const string SETTINGS_URL = "api/agent/settings/flowserver";

    private static readonly Lazy<Task<ServerSettings>> _settingsLazy = new(() => LoadSettingsFromServer());
    private static readonly object _settingsLock = new object();


    /// <summary>
    /// Loads settings from the server. Caches the settings after the first fetch.
    /// </summary>
    /// <returns>The flow server settings</returns>
    public static async Task<ServerSettings> GetSettingsFromServer()
    {
        lock (_settingsLock)
        {
            if (AgentContext.ServerSettings != null)
            {
                _logger.LogInformation("Using externally set server settings");
                return AgentContext.ServerSettings;
            }
        }

        return await _settingsLazy.Value;
    }

    /// <summary>
    /// Internal method that actually loads settings from the server
    /// </summary>
    private static async Task<ServerSettings> LoadSettingsFromServer()
    {
        if (!SecureApi.IsReady)
        {
            _logger.LogWarning("App server secure API is not ready, cannot load settings from server");
            throw new Exception("App server secure API is not ready, cannot load settings from server");
        }

        try
        {
            var client = SecureApi.Instance.Client;
            var httpResult = await client.GetAsync(SETTINGS_URL);

            
            if (httpResult.StatusCode != HttpStatusCode.OK)
            {
                throw new Exception($"Failed to get settings from server. Status code: {httpResult.StatusCode}");
            }

            return await ParseSettingsResponse(httpResult);
        }
        catch (Exception e)
        {
            _logger.LogError($"Failed to load settings from server {e.Message}");
            throw new Exception($"Failed to load settings from server {e.Message}", e);
        }
    }


    /// <summary>
    /// Parses the server response into a Knowledge object
    /// </summary>
    private static async Task<ServerSettings> ParseSettingsResponse(HttpResponseMessage httpResult)
    {
        var response = await httpResult.Content.ReadAsStringAsync();

        try
        {
            var options = new JsonSerializerOptions
            { 
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            
            var settings = JsonSerializer.Deserialize<ServerSettings>(response, options);

            if (settings == null)
            {
                _logger.LogError($"Failed to deserialize settings from server: {response}");
                throw new Exception($"Failed to deserialize settings from server: {response}");
            }

            if (settings.FlowServerUrl == null || settings.FlowServerNamespace == null)
            {
                _logger.LogError("Flow server URL or namespace is not set, cannot connect to flow server");
                throw new Exception("Flow server URL or namespace is not set, cannot connect to flow server");
            }

            if (settings.FlowServerCertBase64 == null || settings.FlowServerPrivateKeyBase64 == null)
            {
                _logger.LogWarning("Flow server cert or private key is not set, using default TLS config");
            }
            else
            {
                _logger.LogInformation("Flow server certificates are available for mTLS connection");
                
                if (settings.FlowServerRootCACertBase64 != null)
                {
                    _logger.LogInformation("CA certificate is available for server validation");
                }
                else
                {
                    _logger.LogWarning("CA certificate is not available, server validation may be limited");
                }
                
                if (settings.FlowServerDomain != null)
                {
                    _logger.LogInformation($"TLS domain is set for SNI: {settings.FlowServerDomain}");
                }
                else
                {
                    _logger.LogWarning("TLS domain is not set, SNI may not work properly");
                }
            }

            // Override FlowServerUrl with environment variable if available
            var workflowServerUrl = Environment.GetEnvironmentVariable("TEMPORAL_SERVER_URL");
            if (!string.IsNullOrWhiteSpace(workflowServerUrl))
            {
                _logger.LogInformation($"Overriding FlowServerUrl from '{settings.FlowServerUrl}' to '{workflowServerUrl}' using WORKFLOW_SERVER_URL environment variable");
                settings.FlowServerUrl = workflowServerUrl;
            }

            _logger.LogInformation($"Settings successfully loaded from server. e.g. Temporal server: {settings.FlowServerUrl}");
            
            // Debug: Log what certificates we received
            _logger.LogInformation("=== DEBUG: Server Response Analysis ===");
            _logger.LogInformation($"FlowServerCertBase64: {(string.IsNullOrEmpty(settings.FlowServerCertBase64) ? "NULL" : $"Present ({settings.FlowServerCertBase64.Length} chars)")}");
            _logger.LogInformation($"FlowServerPrivateKeyBase64: {(string.IsNullOrEmpty(settings.FlowServerPrivateKeyBase64) ? "NULL" : $"Present ({settings.FlowServerPrivateKeyBase64.Length} chars)")}");
            _logger.LogInformation($"FlowServerRootCACertBase64: {(string.IsNullOrEmpty(settings.FlowServerRootCACertBase64) ? "NULL" : $"Present ({settings.FlowServerRootCACertBase64.Length} chars)")}");
            _logger.LogInformation($"FlowServerDomain: {(string.IsNullOrEmpty(settings.FlowServerDomain) ? "NULL" : settings.FlowServerDomain)}");
            _logger.LogInformation("=== END DEBUG ===");
            
            return settings;
        } 
        catch (Exception e)
        {
            _logger.LogError($"Failed to deserialize settings from server: {response} {e.Message}", e);
            throw new Exception($"Failed to deserialize settings from server: {response} {e.Message}", e);
        }
    }
}
