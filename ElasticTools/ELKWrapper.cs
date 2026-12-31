using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Nest;
using Newtonsoft.Json;
using System.Reflection;
using Elasticsearch.Net;

namespace ElasticTools
{
    /// <summary>
    /// Provides a wrapper for interacting with Elasticsearch using NEST.
    /// </summary>
    /// <typeparam name="T">The type of documents stored in Elasticsearch.</typeparam>

    public class ELKWrapper<T> : IELKWrapper<T> where T : class
    {
        private readonly IElasticClient _client;
        private readonly string _aliasName;
        private readonly string _indexName;
        private readonly ElasticSearchSettings _settings;

        /// <summary>
        /// Initializes a new instance of the <see cref="ELKWrapper{T}"/> class.
        /// </summary>
        /// <param name="settingsAccessor">The settings accessor for Elasticsearch.</param>
        /// <param name="indexName">The name of the index.</param>
        /// <param name="aliasName">The name of the alias. If not provided, it defaults to the index name.</param>
        /// <param name="customSerializer">A function to provide a custom JSON serializer for the type.</param>

        public ELKWrapper(
            ElasticSearchSettings settingsAccessor,
            string indexName,
            string? aliasName = null,
            Func<Type, JsonConverter>? customSerializer = null)
        {
            try
            {
                _settings = settingsAccessor ?? throw new ArgumentNullException(nameof(settingsAccessor));
                _indexName = indexName ?? throw new ArgumentNullException(nameof(indexName));
                _aliasName = string.IsNullOrEmpty(aliasName) ? indexName : aliasName;
                // Create the connection pool based on the alias
                IConnectionPool pool;
                if (_settings.SingleNode)
                {
                    pool = new SingleNodeConnectionPool(new Uri(_settings.Url));
                }
                else
                {
                    // Assuming the URI contains a comma-separated list of nodes for the StaticConnectionPool
                    var nodes = _settings.Url.Split(',').Select(url => new Uri(url)).ToArray();
                    pool = new StaticConnectionPool(nodes);
                }

                var settings = new ConnectionSettings(pool, (builtin, s) =>
                {
                    // ElasticJsonSerializer ignores a null converter, so callers may omit customSerializer.
                    return new ElasticJsonSerializer(customSerializer?.Invoke(typeof(T)));
                });

                settings.BasicAuthentication(_settings.Username, _settings.Password)
                .DefaultIndex(_aliasName) // Use the alias as the default index
                .DefaultMappingFor<T>(m => m
                    .IndexName(_indexName)
                )
                .PrettyJson()
                .DefaultFieldNameInferrer(p => char.ToLowerInvariant(p[0]) + p.Substring(1));

                // Default behaviour is platform certificate validation. Both branches below are explicit opt-in.
                if (_settings.AllowInsecureTls)
                {
                    settings.ServerCertificateValidationCallback((o, certificate, chain, errors) => true);
                }
                else if (_settings.TrustedCertificateFingerprints.Count > 0)
                {
                    var pinned = _settings.TrustedCertificateFingerprints;
                    settings.ServerCertificateValidationCallback((o, certificate, chain, errors) =>
                        certificate is X509Certificate2 cert && HasTrustedFingerprint(cert, pinned));
                }

                if (_settings.EnableRequestTracing)
                {
                    // Bodies are only buffered so the trace below can read them; without this NEST streams them away.
                    settings.DisableDirectStreaming();
                    settings.OnRequestCompleted(apiCallDetails =>
                    {
                        Debug.WriteLine(apiCallDetails.Uri + "\n" +
                                        (apiCallDetails.RequestBodyInBytes != null
                                            ? Encoding.UTF8.GetString(apiCallDetails.RequestBodyInBytes)
                                            : ""));
                    });
                }

                _client = new ElasticClient(settings);

                EnsureMappingIsCorrect(indexName);
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Exception during Elasticsearch initialization: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Indexes a document in Elasticsearch.
        /// </summary>
        /// <param name="document">The document to be indexed.</param>
        /// <returns>The generated ID of the indexed document.</returns>
        public string IndexDocument(T document)
        {
            try
            {
                // Note: Do not specify Id when indexing, let Elasticsearch generate it
                var indexResponse = _client.Index(document, i => i
                    .Index(_indexName)
                    .Refresh(Refresh.WaitFor)
                );

                if (!indexResponse.IsValid || indexResponse.OriginalException != null)
                {
                    throw new Exception($"Failed to index document. Debug information: {indexResponse.DebugInformation}");
                }

                // Get the generated _id
                var documentId = indexResponse.Id;

                // Return the generated _id
                return documentId;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Exception during document indexing: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Pages through a query using the Elasticsearch scroll API.
        /// </summary>
        /// <param name="queryFunc">Function to define the query.</param>
        /// <param name="sortFunc">Function to define sorting.</param>
        /// <param name="aggregationFunc">Function to define aggregations.</param>
        /// <param name="pageSize">Number of documents returned, and the number pulled per scroll round trip.</param>
        /// <param name="pageIndex">Zero-based page to return. Scrolling stops as soon as that page is complete.</param>
        /// <param name="scrollTime">Time to keep the scroll cursor open.</param>
        /// <returns>The documents on the requested page in sort order, empty when the page lies past the end of the result set.</returns>
        public async Task<IList<T>> ScrollSearchAsync(
             Func<QueryContainerDescriptor<T>, QueryContainer> queryFunc,
             Func<SortDescriptor<T>, IPromise<IList<ISort>>> sortFunc,
             Func<AggregationContainerDescriptor<T>, IAggregationContainer>? aggregationFunc = null,
             int pageSize = 1000,
             int pageIndex = 0,
             string scrollTime = "1m")
        {
            try
            {
                // A scroll request may not carry "from": Elasticsearch answers 400 action_request_validation_exception.
                // The offset is applied to the drained documents instead, so the only server-side knob is the batch size.
                var searchDescriptor = new SearchDescriptor<T>()
                    .Index(_indexName)
                    .Sort(sortFunc)
                    .Size(pageSize)
                    .Query(q => queryFunc(q));

                // Include all fields if none are specified
                var fieldsToInclude = GetFieldNamesFromAttributes<T>().ToArray();

                if (fieldsToInclude.Any())
                {
                    searchDescriptor.Source(sf => sf.Includes(i => i.Fields(fieldsToInclude)));
                }

                if (aggregationFunc != null)
                {
                    searchDescriptor.Aggregations(aggs => aggregationFunc(aggs));
                }

                var initialSearchResponse = await _client.SearchAsync<T>(searchDescriptor.Scroll(scrollTime));

                if (!initialSearchResponse.IsValid || initialSearchResponse.OriginalException != null)
                {
                    HandleElasticsearchException(initialSearchResponse, "Initial search");
                }

                var documents = new List<T>();
                var scrollId = initialSearchResponse.ScrollId;
                var needed = (pageIndex + 1) * pageSize;

                while (initialSearchResponse.IsValid && initialSearchResponse.Documents.Any())
                {
                    documents.AddRange(initialSearchResponse.Documents);

                    // Beyond the requested page the remaining hits are never read, so stop pulling.
                    if (documents.Count >= needed) break;

                    var scrollResponse = await _client.ScrollAsync<T>(scrollTime, scrollId);
                    if (!scrollResponse.IsValid || scrollResponse.OriginalException != null)
                    {
                        HandleElasticsearchException(scrollResponse, "Scroll");
                    }

                    scrollId = scrollResponse.ScrollId;
                    initialSearchResponse = scrollResponse;
                }

                var clearScrollResponse = await _client.ClearScrollAsync(cs => cs.ScrollId(scrollId));
                if (!clearScrollResponse.IsValid || clearScrollResponse.OriginalException != null)
                {
                    HandleElasticsearchException(clearScrollResponse, "Clear scroll");
                }

                return documents.Skip(pageIndex * pageSize).Take(pageSize).ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Exception during scrolling search: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Retrieves the field mappings for the specified index.
        /// </summary>
        /// <returns>The field mappings response.</returns>
        public GetMappingResponse? GetFieldMappings()
        {
            var mappingResponse = _client.Indices.GetMapping<T>(descriptor => descriptor.Index(_indexName));


            if (!mappingResponse.IsValid)
            {
                // Handle the case where retrieving the mapping failed
                throw new InvalidOperationException($"Failed to retrieve mapping. Error: {mappingResponse.DebugInformation}");
            }
            else
            {
                return mappingResponse;
            }
        }

        /// <summary>
        /// Creates an alias for the specified index.
        /// </summary>
        /// <param name="aliasName">The name of the alias.</param>
        /// <param name="indexName">The name of the index.</param>
        public void CreateAlias(string aliasName, string indexName)
        {
            try
            {
                var createAliasResponse = _client.Indices.PutAlias(indexName, aliasName);

                if (!createAliasResponse.IsValid)
                {
                    var errorMessage = createAliasResponse.ServerError?.ToString();
                    throw new Exception($"Failed to create alias: {aliasName} for index: {indexName}. Debug information: {createAliasResponse.DebugInformation}. Server Error: {errorMessage}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Exception during alias creation: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Deletes the specified index.
        /// </summary>
        /// <param name="indexName">The name of the index to delete.</param>
        public void DeleteIndex(string indexName)
        {
            // Assuming "_client" is your Elasticsearch client instance
            var deleteIndexResponse = _client.Indices.Delete(Indices.Index(indexName));

            if (!deleteIndexResponse.IsValid)
            {
                // Handle the case where deleting the index failed
                throw new InvalidOperationException($"Failed to delete index {indexName}. Error: {deleteIndexResponse.DebugInformation}");
            }
        }

        /// <summary>
        /// Retrieves a document by its ID from Elasticsearch.
        /// </summary>
        /// <param name="documentId">The ID of the document to retrieve.</param>
        /// <returns>The retrieved document, or <c>null</c> when no document has that ID.</returns>
        public T? GetDocumentById(string documentId)
        {
            try
            {
                var getResponse = _client.Get<T>(documentId, g => g.Index(_indexName));

                if (!getResponse.IsValid && getResponse.OriginalException != null)
                {
                    HandleElasticsearchException(getResponse, "Get document");
                }

                // A missing document is an ordinary answer to a lookup, so it travels through the
                // nullable return instead of an exception the caller has to string-match.
                return getResponse.Found ? getResponse.Source : null;
            }
            catch (Exception ex)
            {
                // Log or handle the exception as needed
                Console.WriteLine($"Exception during document retrieval: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Updates a document in Elasticsearch.
        /// </summary>
        /// <param name="documentId">The ID of the document to update.</param>
        /// <param name="updatedDocument">The updated document.</param>
        public void UpdateDocument(string documentId, T updatedDocument)
        {
            var updateResponse = _client.Update<T>(documentId, u => u
                .Doc(updatedDocument)
                .Index(_indexName)
            );

            if (!updateResponse.IsValid || updateResponse.OriginalException != null)
            {
                HandleElasticsearchException(updateResponse, "Update document");
            }
        }

        /// <summary>
        /// Updates a document with optimistic concurrency in Elasticsearch.
        /// </summary>
        /// <param name="documentId">The ID of the document to update.</param>
        /// <param name="updatedDocument">The updated document.</param>
        public void UpdateDocumentConcurrently(string documentId, T updatedDocument)
        {
            try
            {
                var existingDocument = _client.Get<T>(documentId, g => g.Index(_indexName));

                if (existingDocument.Found)
                {
                    var updateResponse = _client.Update<T, object>(documentId, u => u
                        .Index(_indexName)
                        .Doc(updatedDocument)
                        .IfPrimaryTerm(existingDocument.PrimaryTerm)
                        .IfSequenceNumber(existingDocument.SequenceNumber)
                    );

                    if (!updateResponse.IsValid || updateResponse.OriginalException != null)
                    {
                        HandleElasticsearchException(updateResponse, "Update document");
                    }
                }
                else
                {
                    // Handle the case where the document is not found
                    Console.WriteLine($"Document with ID {documentId} not found.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Exception during document update: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Performs an upsert operation for a document in Elasticsearch.
        /// </summary>
        /// <param name="documentId">The ID of the document to upsert.</param>
        /// <param name="updatedDocument">The updated document for upsert.</param>
        public void UpsertDocument(string documentId, T updatedDocument)
        {
            var updateResponse = _client.Update<T>(documentId, u => u
                .Doc(updatedDocument)
                .Upsert(updatedDocument)  // Add this line for upsert
                .Index(_indexName)        // Specify the index/alias where the document resides
            );

            if (!updateResponse.IsValid || updateResponse.OriginalException != null)
            {
                HandleElasticsearchException(updateResponse, "Upsert document");
            }
        }

        /// <summary>
        /// Deletes a document from Elasticsearch.
        /// </summary>
        /// <param name="documentId">The ID of the document to delete.</param>
        public void DeleteDocument(string documentId)
        {
            var deleteResponse = _client.Delete<T>(documentId, d => d
                .Index(_indexName) // Specify the index/alias from which to delete the document
            );

            if (!deleteResponse.IsValid || deleteResponse.OriginalException != null)
            {
                HandleElasticsearchException(deleteResponse, "Delete document");
            }
        }

        /// <summary>
        /// Ensures that the mapping for the index is correct.
        /// </summary>
        /// <param name="indexName">The name of the index.</param>
        private void EnsureMappingIsCorrect(string indexName)
        {
            var existsResponse = _client.Indices.Exists(indexName);
            if (!existsResponse.Exists)
            {
                CreateMap(indexName, _aliasName); // Pass the alias name to CreateMap
            }
        }

        /// <summary>
        /// Creates a mapping for the specified index and alias.
        /// </summary>
        /// <param name="indexName">The name of the index.</param>
        /// <param name="aliasName">The name of the alias.</param>
        private void CreateMap(string indexName, string aliasName)
        {

            var createIndexResponse = _client.Indices.Create(indexName, c => c
                .Settings(s => s
                    .NumberOfShards(_settings.NumberOfShards)
                    .NumberOfReplicas(_settings.NumberOfReplicas))
                .Map<T>(m => m.AutoMap())
            );

            if (!createIndexResponse.IsValid)
            {
                throw new Exception($"Failed to create index: {indexName}. Debug information: {createIndexResponse.DebugInformation}");
            }


            if (indexName != aliasName)
            {
                var createAliasResponse = _client.Indices.PutAlias(indexName, aliasName);

                if (!createAliasResponse.IsValid)
                {
                    var errorMessage = createAliasResponse.ServerError?.ToString();
                    throw new Exception($"Failed to create alias: {aliasName} for index: {indexName}. Debug information: {createAliasResponse.DebugInformation}. Server Error: {errorMessage}");
                }
            }
        }


        private IEnumerable<string> GetFieldNamesFromAttributes<T>()
        {
            return typeof(T).GetProperties()
                .Where(prop => prop.GetCustomAttribute<JsonIgnoreAttribute>() == null)
                .Select(prop => prop.GetCustomAttribute<KeywordAttribute>())
                .Where(attr => attr != null)
                .Select(attr => char.ToLowerInvariant(attr.Name[0]) + attr.Name.Substring(1));
        }


        internal static bool HasTrustedFingerprint(X509Certificate2 certificate, IReadOnlyList<string> fingerprints)
        {
            // Hashed from RawData on every target framework instead of calling GetCertHash(HashAlgorithmName),
            // which exists only from .NET 5 on: one pinned fingerprint must not mean one thing on net10.0 and
            // another on netstandard2.0. The certificate hash is defined as this hash of the DER encoding.
            byte[] hash;
            using (var sha256 = SHA256.Create())
            {
                hash = sha256.ComputeHash(certificate.RawData);
            }

            var hex = BitConverter.ToString(hash).Replace("-", string.Empty);
            var base64 = Convert.ToBase64String(hash);

            foreach (var candidate in fingerprints)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                var value = candidate.Trim();

                // openssl prints the digest as AA:BB:CC...; stripping separators keeps that form usable.
                var separatorsRemoved = value.Replace(":", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);
                if (separatorsRemoved.Length == hex.Length
                    && string.Equals(separatorsRemoved, hex, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (string.Equals(value, base64, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void HandleElasticsearchException(IResponse response, string operation)
        {
            var errorMessage = response.ServerError?.ToString();
            Console.WriteLine($"Failed to perform {operation}. Debug information: {response.DebugInformation}. Server Error: {errorMessage}");
            throw new Exception($"Failed to perform {operation}. Debug information: {response.DebugInformation}. Server Error: {errorMessage}");
        }
    }
}
