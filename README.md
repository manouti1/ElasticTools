# ElasticTools

[![CI](https://github.com/manouti1/ElasticTools/actions/workflows/ci.yml/badge.svg)](https://github.com/manouti1/ElasticTools/actions/workflows/ci.yml)

ElasticTools is a .NET library for simplified interactions with Elasticsearch.
The entry point is the generic `ELKWrapper<T>` class; the name is historical and
covers Elasticsearch only, not Logstash or Kibana.

  

## Installation

Install the ElasticTools library using NuGet Package Manager:

      
    dotnet add  package  ElasticTools

## **Usage**

**Initialize ELKWrapper:**

    using ElasticTools;

    var elkWrapper  =  new  ELKWrapper<MyDocument>(settings, "myIndex", "myAlias");

**Indexing**

    var document  =  new  MyDocument  {  /*  Document  properties  */  };
    
    var documentId  =  elkWrapper.IndexDocument(document);

**Searching**

    var searchResults  =  elkWrapper.ScrollSearchAsync(
    
    q =>  q.MatchAll(),
    
    s =>  s.Descending(f =>  f.Timestamp),
    
    pageSize: 10,
    
    pageIndex: 0,
    
    scrollTime: "1m"
    
    ).Result;

**Alias Management**

    elkWrapper.CreateAlias("myAlias", "myIndex");

**Document CRUD  Operations**

    var retrievedDocument  =  elkWrapper.GetDocumentById("documentId");
    
    elkWrapper.UpdateDocument("documentId", updatedDocument);
    
    elkWrapper.DeleteDocument("documentId");

**Configuration**

Configure ELKWrapper  with  an  instance  of  ElasticSearchSettings:


    var settings  =  new  ElasticSearchSettings
    
    {
    
    Url =  "https://your-elasticsearch-cluster",
    
    Username =  "your-username",
    
    Password =  "your-password",
    
    // TLS validation is on by default. Opt in explicitly if you need otherwise:
    
    // AllowInsecureTls = true,          // skips certificate validation entirely
    
    // TrustedCertificateFingerprints = new[] { "SHA256-of-your-self-signed-cert" },
    
    // EnableRequestTracing = true,      // writes request bodies to Debug; may contain personal data
    
    };

    var elkWrapper  =  new  ELKWrapper<MyDocument>(settings, "myIndex", "myAlias");

**Contributing**

Contributions are  welcome!  If  you  encounter  issues  or  have  suggestions,  please  open  an  issue  or  submit  a  pull  request.



