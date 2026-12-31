using ElasticTools;
using Nest;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ELKTests
{

    [TestClass]
    public class ELKWrapperTests
    {
        private const string IndexAlias = "test_alias";
        private const string IndexName = "test_index";

        // Credentials come from the environment so CI can inject them; the defaults suit a local dev container.
        private static readonly ElasticSearchSettings TestSettings = new()
        {
            Url = Environment.GetEnvironmentVariable("ELASTIC_URL") ?? "https://localhost:9200",
            Username = Environment.GetEnvironmentVariable("ELASTIC_USER") ?? "elastic",
            Password = Environment.GetEnvironmentVariable("ELASTIC_PASS") ?? "changeme",
            SingleNode = true,
            // The test container presents a self-signed certificate. Production callers must not set this.
            AllowInsecureTls = true
        };


        // Class initialization method that runs once before any test method
        [TestInitialize]
        public void TestInitialize()
        {
            // This method is responsible for creating some sample data in Elasticsearch
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Sample data for testing
            var people = new List<Person>
            {
            new Person { Name = "John Doe", Age = 25, City = "New York" },
            new Person { Name = "Jane Doe", Age = 30, City = "Los Angeles" },
            new Person { Name = "Bob Smith", Age = 35, City = "New York" },
            new Person { Name = "Alice Johnson", Age = 28, City = "Chicago" },
            new Person { Name = "Charlie Brown", Age = 22, City = "Los Angeles" }
        };

            // Index each person document
            foreach (var person in people)
            {
                elkWrapper.IndexDocument(person);
            }

            // Writes reach a GET immediately but a search only after the next refresh, so every
            // test has to wait on the query path it asserts against.
            WaitForSearch(elkWrapper, people => people.Count >= 5, "the five sample documents");
        }

        [TestCleanup]
        public void Cleanup()
        {
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Clean up any resources after each test
            elkWrapper.DeleteIndex(IndexName);
        }

        [TestMethod]
        public async Task ScrollSearchAsync_ShouldReturnResultsWithAggregation()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var results = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(), // Match all documents
                s => s.Descending(f => f.Age), // Sort by Age in descending order
                aggregationFunc: aggs => aggs
                    .Terms("city.keyword", t => t.Field(f => f.City.Suffix("keyword")).Size(10)), // Aggregate by City using the ".keyword" field
                pageSize: 10,
                pageIndex: 0,
                scrollTime: "1m"
            );

            // Assert
            Assert.IsNotNull(results);
            Assert.IsTrue(results.Count > 0, "Expected to get results from the scroll search.");
            Assert.IsTrue(results.All(p => !string.IsNullOrEmpty(p.City)), "Each result should have a City.");
            // Add assertions for aggregation/grouping if needed
        }


        [TestMethod]
        public async Task ScrollSearchAsync_ShouldReturnResultsWithSorting()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var results = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Descending(f => f.Age),
                pageSize: 10,
                pageIndex: 0,
                scrollTime: "1m"
            );

            // Assert
            Assert.IsNotNull(results);
            Assert.IsTrue(results.Count > 0, "Expected to get results from the scroll search.");
            Assert.IsTrue(results.All(p => !string.IsNullOrEmpty(p.City)), "Each result should have a City.");
            Assert.IsTrue(results.SequenceEqual(results.OrderByDescending(p => p.Age)), "Results should be sorted by Age in descending order.");
        }

        // Sample ages sorted descending are 35, 30, 28, 25, 22, so each page below names an exact pair.
        [TestMethod]
        public async Task ScrollSearchAsync_PageIndexBeyondZero_ReturnsThatWindow()
        {
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            var page = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Descending(f => f.Age),
                pageSize: 2,
                pageIndex: 1);

            CollectionAssert.AreEqual(new[] { 28, 25 }, page.Select(p => p.Age).ToArray(),
                "pageIndex 1 must yield the third and fourth documents, not the whole match set.");
        }

        [TestMethod]
        public async Task ScrollSearchAsync_FirstPage_IsLimitedToPageSize()
        {
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            var page = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Descending(f => f.Age),
                pageSize: 2,
                pageIndex: 0);

            CollectionAssert.AreEqual(new[] { 35, 30 }, page.Select(p => p.Age).ToArray(),
                "pageSize is a result limit, not only a scroll batch size.");
        }

        [TestMethod]
        public async Task ScrollSearchAsync_LastPartialPage_ReturnsRemainingDocuments()
        {
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            var page = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Descending(f => f.Age),
                pageSize: 2,
                pageIndex: 2);

            CollectionAssert.AreEqual(new[] { 22 }, page.Select(p => p.Age).ToArray(),
                "The final page holds the single leftover document.");
        }

        [TestMethod]
        public async Task ScrollSearchAsync_PagePastTheEnd_ReturnsEmptyWithoutThrowing()
        {
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            var page = await elkWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Descending(f => f.Age),
                pageSize: 2,
                pageIndex: 9);

            Assert.AreEqual(0, page.Count, "A page beyond the last document is empty, not an error.");
        }

        [TestMethod]
        public async Task ScrollSearchAsync_ShouldReturnResultsWithCustomQuery()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var results = await elkWrapper.ScrollSearchAsync(
                q => q.Term(t => t.Field(f => f.City.Suffix("keyword")).Value("New York")),
                s => s.Ascending(f => f.Age),
                pageSize: 10,
                pageIndex: 0,
                scrollTime: "1m"
            );

            // Assert
            Assert.IsNotNull(results);
            Assert.IsTrue(results.Count > 0, "Expected to get results from the scroll search.");
            Assert.IsTrue(results.All(p => p.City == "New York"), "Each result should have City 'New York'.");
            Assert.IsTrue(results.SequenceEqual(results.OrderBy(p => p.Age)), "Results should be sorted by Age in ascending order.");
        }

        [TestMethod]
        public void UpdateDocument_ShouldUpdateDocumentSuccessfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var personToUpdate = new Person { Name = "John Doe II", Age = 26, City = "New York" };
            var id = elkWrapper.IndexDocument(personToUpdate); // Index the document first

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "John Doe II" && p.Age == 26),
                "the initial age of 26");

            personToUpdate.Age = 27; // Update the Age
            elkWrapper.UpdateDocument(id, personToUpdate);

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "John Doe II" && p.Age == 27),
                "the updated age of 27");

            // Assert
            var updatedPerson = elkWrapper.ScrollSearchAsync(
                q => q.MatchPhrase(t => t.Field(f => f.Name).Query("John Doe II")),
                s => s.Descending(f => f.Age),
                pageSize: 1,
                pageIndex: 0,
                scrollTime: "1m"
            ).Result.FirstOrDefault();

            // Use more specific assertions
            Assert.IsNotNull(updatedPerson, "Updated person should not be null.");
            Assert.AreEqual(personToUpdate.Age, updatedPerson?.Age, "Age should be updated successfully.");
        }

        [TestMethod]
        public void DeleteDocument_ShouldDeleteDocumentSuccessfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var personToDelete = new Person { Name = "Delete Me", Age = 31, City = "Beirut" };
            var id = elkWrapper.IndexDocument(personToDelete); // Index the document first

            WaitForSearch(elkWrapper, people => people.Count == 6, "the extra document to become searchable");

            elkWrapper.DeleteDocument(id);

            // Assert
            WaitForSearch(elkWrapper, people => people.Count == 5, "the deleted document to leave search");
            Assert.IsNull(elkWrapper.GetDocumentById(id), "Deleted document should not be retrievable.");
        }

        [TestMethod]
        public void UpsertDocument_UpdatesExistingPerson_Successfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);
            var personToUpdate = new Person { Name = "John Dow", Age = 26, City = "New York" };
            var documentId = elkWrapper.IndexDocument(personToUpdate); // Index the document first

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "John Dow" && p.Age == 26),
                "the existing person at age 26");

            // Update the age
            personToUpdate.Age = 27;

            // Act
            elkWrapper.UpsertDocument(documentId, personToUpdate);

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "John Dow" && p.Age == 27),
                "the upserted age of 27");

            // Assert
            // Retrieve the person from Elasticsearch and assert that the age is updated
            var updatedPerson = elkWrapper.ScrollSearchAsync(
                q => q.MatchPhrase(t => t.Field(f => f.Name).Query("John Dow")),
                s => s.Descending(f => f.Age),
                pageSize: 1,
                pageIndex: 0,
                scrollTime: "1m"
            ).Result.FirstOrDefault();

            Assert.IsNotNull(updatedPerson, "Updated person should not be null.");
            Assert.AreEqual(personToUpdate.Age, updatedPerson.Age, "Age should be updated successfully.");
        }

        [TestMethod]
        public void UpsertDocument_CreatesNewPerson_Successfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);
            // Upsert against an id that does not exist yet, which is the create branch the test name promises.
            var newPerson = new Person { Name = "Fresh Person", Age = 33, City = "Tripoli" };
            var documentId = Guid.NewGuid().ToString();

            // Act
            elkWrapper.UpsertDocument(documentId, newPerson);

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "Fresh Person"),
                "the upserted document to be created");

            // Assert
            // Retrieve the person from Elasticsearch and assert its properties
            var retrievedPerson = elkWrapper.ScrollSearchAsync(
                q => q.MatchPhrase(t => t.Field(f => f.Name).Query("Fresh Person")),
                s => s.Descending(f => f.Age),
                pageSize: 1,
                pageIndex: 0,
                scrollTime: "1m"
            ).Result.FirstOrDefault();

            Assert.IsNotNull(retrievedPerson, "Retrieved person should not be null.");
            Assert.AreEqual(newPerson.Name, retrievedPerson.Name, "Names should match.");
            Assert.AreEqual(newPerson.Age, retrievedPerson.Age, "Ages should match.");
            Assert.AreEqual(newPerson.City, retrievedPerson.City, "Cities should match.");
        }

        [TestMethod]
        public void IndexDocument_ShouldIndexDocumentSuccessfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            var newPerson = new Person { Name = "New Person", Age = 40, City = "London" };
            elkWrapper.IndexDocument(newPerson);

            WaitForSearch(elkWrapper, people => people.Any(p => p.Name == "New Person"),
                "the indexed document to be searchable");

            // Assert
            var indexedPerson = elkWrapper.ScrollSearchAsync(
                q => q.MatchPhrase(m => m.Field(f => f.Name).Query("New Person")),
                s => s.Descending(f => f.Age),
                pageSize: 1,
                pageIndex: 0,
                scrollTime: "1m"
            ).Result.FirstOrDefault();

            Assert.IsNotNull(indexedPerson, "Indexed person should not be null.");
            Assert.AreEqual(newPerson.Age, indexedPerson.Age, "Age should be indexed successfully.");
        }

        [TestMethod]
        public void CreateAlias_ShouldCreateAliasSuccessfully()
        {
            // Arrange
            var elkWrapper = new ELKWrapper<Person>(TestSettings, IndexName, IndexAlias);

            // Act
            elkWrapper.CreateAlias("new_alias", IndexName);

            // Assert through a wrapper bound to the new alias; reading through the original one
            // would only prove the alias that already existed.
            var aliasWrapper = new ELKWrapper<Person>(TestSettings, IndexName, "new_alias");
            var aliasExists = aliasWrapper.ScrollSearchAsync(
                q => q.MatchAll(),
                s => s.Ascending(f => f.Age),
                pageSize: 1,
                pageIndex: 0,
                scrollTime: "1m"
            ).Result.Any();

            Assert.IsTrue(aliasExists, "Alias should exist.");
        }


        // Elasticsearch answers a GET from the translog in real time but a search only from refreshed
        // segments, so waiting on document existence proves nothing about the search path under test.
        private static void WaitForSearch(ELKWrapper<Person> elkWrapper, Func<IList<Person>, bool> isSearchable, string because)
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var people = elkWrapper.ScrollSearchAsync(
                    q => q.MatchAll(),
                    s => s.Descending(f => f.Age),
                    pageSize: 100,
                    pageIndex: 0,
                    scrollTime: "1m"
                ).Result;

                if (isSearchable(people))
                {
                    return;
                }

                Thread.Sleep(200);
            }

            Assert.Fail($"Timed out after 10s waiting for search to reflect {because}.");
        }

    }
}
