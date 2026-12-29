---
layout: default
title: Fetch
parent: Lab
nav_order: 1
description: "Send an HTTP request from a .NET expression tree with Fetch and IHttpClientFactory."
---

# Fetch

`FetchExpression` performs an HTTP request via `IHttpClientFactory` within an expression tree.
It gets `IHttpClientFactory` from the service provider that you compile with, and produces a
`Task<HttpResponseMessage>`.

---

## Factory Methods

```csharp
using static Hyperbee.Expressions.Lab.ExpressionExtensions;
```

```csharp
FetchExpression Fetch(
    Expression clientName,
    Expression url )

FetchExpression Fetch(
    Expression clientName,
    Expression url,
    Expression method,
    Expression content = null,
    Expression headers = null )
```

| Parameter | Type | Description |
|-----------|------|-------------|
| `clientName` | `Expression` (string) | Name of the client in `IHttpClientFactory`. Use `""` for the default client |
| `url` | `Expression` (string) | Request URL |
| `method` | `Expression` (`HttpMethod`) | The HTTP method. Without it, the request is a `GET` |
| `content` | `Expression` (`HttpContent`) | Request body content |
| `headers` | `Expression` (`Dictionary<string, string>`) | Additional request headers |

---

## Usage

### Simple GET Request

```csharp
using static System.Linq.Expressions.Expression;
using static Hyperbee.Expressions.ExpressionExtensions;
using static Hyperbee.Expressions.Lab.ExpressionExtensions;

var response = Variable( typeof(HttpResponseMessage), "response" );

var asyncBlock = BlockAsync(
    [response],
    Assign(
        response,
        Await( Fetch( Constant( "" ), Constant( "https://api.example.com/data" ) ) )
    ),
    response
);

// serviceProvider comes from a container with services.AddHttpClient()
var lambda = Lambda<Func<Task<HttpResponseMessage>>>( asyncBlock );
var fn = lambda.Compile( serviceProvider );
var result = await fn();
```

### Read Response as JSON

```csharp
var fetch = Fetch( Constant( "" ), Constant( "https://api.example.com/user/1" ) );

// ReadJson chains the deserialization onto the fetch
var user = Variable( typeof(User), "user" );

var asyncBlock = BlockAsync(
    [user],
    Assign( user, Await( ReadJson( fetch, typeof(User) ) ) ),
    user
);
```

### POST with Content

```csharp
var fetch = Fetch(
    clientName: Constant( "" ),
    url: Constant( "https://api.example.com/data" ),
    method: Constant( HttpMethod.Post ),
    content: Constant( new StringContent( """{"key":"value"}""", Encoding.UTF8, "application/json" ) )
);
```

### Named HTTP Client

```csharp
// Uses the named client registered as "api-client" in AddHttpClient(...)
var fetch = Fetch(
    clientName: Constant( "api-client" ),
    url: Constant( "https://internal.api/endpoint" )
);
```

---

## Read the Response

These methods are in `ExpressionExtensions` too. Each takes the `Fetch` or a response, and returns a task, so wrap it
in `Await`:

| Method | Returns | Description |
|--------|---------|-------------|
| `ReadJson( fetch, type )` | `Task<T>` | Deserialize response body as JSON |
| `ReadText( fetch )` | `Task<string>` | Read response body as string |
| `ReadBytes( fetch )` | `Task<byte[]>` | Read response body as bytes |
| `ReadStream( fetch )` | `Task<Stream>` | Read response body as stream |

---

## Notes

- `FetchExpression` implements `IDependencyInjectionExpression`. `Compile(serviceProvider)`
  gives it the provider, and `IHttpClientFactory` is resolved each time the delegate runs.
- `FetchExpression.Type` is `typeof(Task<HttpResponseMessage>)` -- wrap in `Await` inside an async block.
