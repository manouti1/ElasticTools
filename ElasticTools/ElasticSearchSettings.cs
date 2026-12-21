namespace ElasticTools
{
    /// <summary>
    /// Connection and index configuration for <see cref="ELKWrapper{T}"/>.
    /// </summary>
    public class ElasticSearchSettings
    {
        /// <summary>Creates settings with default values.</summary>
        public ElasticSearchSettings() { }

        /// <summary>Creates settings for a single secured Elasticsearch node.</summary>
        /// <param name="url">Base URL of the cluster, e.g. <c>https://search.internal:9200</c>.</param>
        /// <param name="username">Basic authentication user name.</param>
        /// <param name="password">Basic authentication password.</param>
        /// <param name="indexName">Default index name.</param>
        public ElasticSearchSettings(string url, string username, string password, string indexName)
        {
            Url = url;
            Username = username;
            Password = password;
            IndexName = indexName;
        }

        /// <summary>Basic authentication user name.</summary>
        public string Username { get; set; } = string.Empty;

        /// <summary>Basic authentication password. Supply from configuration or a secret store, never from source control.</summary>
        public string Password { get; set; } = string.Empty;

        /// <summary>Base URL, or a comma-separated list of node URLs when <see cref="SingleNode"/> is false.</summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>Default index name.</summary>
        public string IndexName { get; set; } = string.Empty;

        /// <summary>When true, connects to <see cref="Url"/> as a single node. When false, treats <see cref="Url"/> as a comma-separated node list.</summary>
        public bool SingleNode { get; set; }

        /// <summary>Number of shards used when the wrapper creates an index.</summary>
        public int NumberOfShards { get; set; } = 1;

        /// <summary>Number of replicas used when the wrapper creates an index.</summary>
        public int NumberOfReplicas { get; set; } = 0;

        /// <summary>
        /// Skips TLS certificate validation. <b>Defaults to false and should stay false outside a local
        /// development container.</b> Setting this to true sends the configured username and password over a
        /// connection that accepts any certificate, including one produced by a man-in-the-middle.
        /// </summary>
        public bool AllowInsecureTls { get; set; }

        /// <summary>
        /// SHA-256 certificate fingerprints explicitly trusted, used instead of the platform certificate
        /// store. The intended mechanism for private clusters with self-signed certificates. Each entry may
        /// be hex as <c>openssl x509 -fingerprint -sha256</c> prints it (colons and dashes optional) or
        /// standard Base64; anything else simply never matches, so the connection fails.
        /// </summary>
        public IReadOnlyList<string> TrustedCertificateFingerprints { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Writes request and response bodies to the <see cref="System.Diagnostics.Debug"/> trace listener.
        /// Document contents are included, so leave this off in any environment holding real user data.
        /// </summary>
        public bool EnableRequestTracing { get; set; }
    }
}
