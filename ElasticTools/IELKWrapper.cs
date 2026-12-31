using Nest;

namespace ElasticTools
{
    /// <summary>
    /// Data operations for a single document type <typeparamref name="T"/> against one index/alias.
    /// </summary>
    /// <typeparam name="T">The document type. Mapped to an index by <see cref="ELKWrapper{T}"/>.</typeparam>
    public interface IELKWrapper<T> where T : class
    {
        /// <summary>
        /// Returns one page of a sorted query, pulling documents through the Elasticsearch scroll API until that page is complete.
        /// </summary>
        /// <param name="queryFunc">Builds the query.</param>
        /// <param name="sortFunc">Builds the sort; scroll requires a stable sort, so include a tiebreaker such as <c>Id</c>.</param>
        /// <param name="aggregationFunc">Optional aggregations, evaluated over the whole match set rather than one page.</param>
        /// <param name="pageSize">Documents to return, and the number pulled per scroll round trip.</param>
        /// <param name="pageIndex">Zero-based page to return; earlier pages are consumed and discarded.</param>
        /// <param name="scrollTime">How long the server keeps the scroll context alive, e.g. <c>"1m"</c>.</param>
        /// <returns>The requested page in sort order, empty when the page lies past the end of the result set.</returns>
        Task<IList<T>> ScrollSearchAsync(
          Func<QueryContainerDescriptor<T>, QueryContainer> queryFunc,
          Func<SortDescriptor<T>, IPromise<IList<ISort>>> sortFunc,
          Func<AggregationContainerDescriptor<T>, IAggregationContainer>? aggregationFunc = null,
          int pageSize = 1000,
          int pageIndex = 0,
          string scrollTime = "1m");
        /// <summary>
        /// Indexes a new document and lets Elasticsearch generate its id.
        /// </summary>
        /// <param name="document">The document to index.</param>
        /// <returns>The generated document id.</returns>
        string IndexDocument(T document);
        /// <summary>Fetches a document by id.</summary>
        /// <param name="documentId">The document id.</param>
        /// <returns>The document, or <c>null</c> when no document matches.</returns>
        T? GetDocumentById(string documentId);
        /// <summary>Deletes a document by id.</summary>
        /// <param name="documentId">The document id.</param>
        void DeleteDocument(string documentId);
        /// <summary>Overwrites a document regardless of any concurrent write.</summary>
        /// <param name="documentId">The document id.</param>
        /// <param name="updatedDocument">The replacement document.</param>
        void UpdateDocument(string documentId, T updatedDocument);
        /// <summary>
        /// Overwrites a document only if it is unchanged since it was read, using Elasticsearch
        /// sequence-number and primary-term preconditions.
        /// </summary>
        /// <param name="documentId">The document id.</param>
        /// <param name="updatedDocument">The replacement document.</param>
        /// <exception cref="InvalidOperationException">Thrown when a competing write landed first.</exception>
        void UpdateDocumentConcurrently(string documentId, T updatedDocument);
        /// <summary>Updates a document, inserting it when it does not exist.</summary>
        /// <param name="documentId">The document id.</param>
        /// <param name="updatedDocument">The document to write.</param>
        void UpsertDocument(string documentId, T updatedDocument);
        /// <summary>Points an alias at an index.</summary>
        /// <param name="aliasName">The alias to create or update.</param>
        /// <param name="indexName">The target index.</param>
        void CreateAlias(string aliasName, string indexName);
        /// <summary>Deletes an index.</summary>
        /// <param name="indexName">The index to delete.</param>
        void DeleteIndex(string indexName);
        /// <summary>Reads the mapping Elasticsearch holds for the current index.</summary>
        /// <returns>The mapping, or <c>null</c> when it could not be read.</returns>
        GetMappingResponse? GetFieldMappings();
    }
}
