# JSON Schema dependencies

Inco Connector compiles these json-everything components from the checked-in source as part of its normal .NET build. The versions and commits match the upstream packages previously referenced by Inco Connector.

| Component | Version | Upstream source |
| --- | --- | --- |
| JsonSchema.Net | 9.4.0 | [399f198](https://github.com/json-everything/json-everything/tree/399f198431f65cf6896fe6038f833ef6d0b27a39/src/JsonSchema) |
| JsonPointer.Net | 7.0.2 | [399f198](https://github.com/json-everything/json-everything/tree/399f198431f65cf6896fe6038f833ef6d0b27a39/src/JsonPointer) |
| Json.More.Net | 3.0.1 | [8b8ab34](https://github.com/json-everything/json-everything/tree/8b8ab34027de5ad9f4ed50808b8e4889ca69cf4d/src/Json.More) |

These are .NET 10 source projects with the upstream assembly names and version numbers. Inco Connector uses the upstream base-language resources and embedded meta-schemas. Four JsonSchema files adapt newer C# syntax for the .NET 8 SDK. `Dialect.cs` and `Vocabulary.cs` use array overloads for variadic parameters, and `ErrorMessages.Keywords.cs` and `EvaluationContext.cs` use explicit backing fields.

## License and attribution

- json-everything is available under the [MIT license](LICENSE). Section 4 of the [upstream maintenance-fee agreement](https://github.com/json-everything/json-everything/blob/399f198431f65cf6896fe6038f833ef6d0b27a39/OSMFEULA.txt) expressly permits independent compilation under the source license without that agreement.
- The `GetEquivalenceHashCode` implementations in `JsonElementExtensions.cs` and `JsonNodeExtensions.cs` incorporate code from [dbc's Stack Overflow answer](https://stackoverflow.com/a/60592310/878701) under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The upstream json-everything authors adapted the code for their JSON types and .NET Standard 2.0. Inco Connector retains those implementations and their attribution.
- The embedded JSON Schema meta-schemas use the BSD 3-Clause option in the [JSON Schema specification license](JSON-Schema.LICENSE.txt).
- JsonPointer uses Humanizer.Core 2.14.1 under its [MIT license](Humanizer.LICENSE.txt).
