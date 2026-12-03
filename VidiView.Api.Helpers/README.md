# VidiView OpenAPI Helpers

### License
This library is licensed under the [MIT License (MIT)](https://opensource.org/license/mit).

VidiView® is a registered trademark of Distributed Medical AB.

### Features
* Targets .NET 8.0 for use with System.Net.Http.HttpClient
* Targets .NET 8.0 with Windows10.0.17763.0 for use with Windows.Web.Http.HttpClient
* Contains helper methods to access the VidiView OpenAPI
* Compliant with the VidiView Server OpenAPI 5.0
* Trimming compatible (`IsTrimmable`), using source generated JSON serialization

### Trimming
All data model types are serialized using source generated metadata, so the library
works in trimmed applications without changes. When reflection based serialization
is disabled (the default for trimmed and AOT compiled applications), note that:
* Custom types serialized with `VidiViewJson.DefaultOptions` must provide their metadata. 
  Create options with `VidiViewJson.CreateOptions(MyJsonContext.Default)` to add your own `JsonSerializerContext`.
* Custom web socket messages must be registered using `WSMessageSerializer.AddMessageType()`, 
  and their metadata provided by assigning `WSMessageSerializer.Options` (see above).

### Supported Runtimes

Officially supports the following runtimes:
* .NET 8.0
* .NET 8.0 and Windows10.0.17763.0

### Documentation
[Documentation Wiki](https://github.com/distributed-medical/VidiView_OpenAPI/wiki/)
