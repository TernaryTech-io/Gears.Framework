using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

/// <summary>
/// Spec fixtures shared by the tests.
/// </summary>
internal static class TestSpecs
{
    internal static readonly string[] CsvHeaders = ["id", "first_name", "last_name", "Empty", "gender", "ip_address"];

    /// <summary>The fluent example from PLAN.md, with an explicit column attribute per header.</summary>
    internal static CodeAssembly CsvExample()
        => CodeAssembly
            .Create("CsvParsing")
            .WithVersion(0, 0, 1)
            .HasClass(c =>
            {
                c.Name = "ParsedEntity";
                foreach (var h in CsvHeaders)
                {
                    c.HasProperty(p =>
                    {
                        p.WithName(h)
                            .WithType<string>()
                            .Nullable()
                            .HasAttribute<ColumnAttribute>()
                            .HasArgument(arg =>
                            {
                                arg.FormatValueLiteral();
                                arg.WithValue(h).SetType<string>();
                            });
                    });
                }
            });

    /// <summary>
    /// The same CSV, letting <see cref="CodeAssembly.SourceNameAttribute"/> add the column
    /// attributes. This is how a downstream library maps headers without writing attributes.
    /// </summary>
    internal static CodeAssembly CsvWithSourceNames()
    {
        var assembly = CodeAssembly.Create("CsvParsing");
        assembly.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        var entity = assembly.HasClass("ParsedEntity").HasBaseClass<EntityBase>();
        foreach (var h in CsvHeaders.Where(h => h != "id"))
            entity.HasProperty(p => p.WithName(h).WithType<string>().Nullable());
        return assembly;
    }

    /// <summary>An entity interface plus a class that derives from a base class and implements it.</summary>
    internal static CodeAssembly EntityWithInterface()
    {
        var assembly = CodeAssembly.Create("People").WithVersion(1, 0, 0);
        assembly.HasInterface("IPerson")
            .HasBaseInterface<IEntity>()
            .HasProperty<string>("Name");
        assembly.HasClass("Person")
            .HasBaseClass<EntityBase>()
            .HasBaseInterface("IPerson")
            .HasProperty<string>("Name");
        return assembly;
    }

    /// <summary>The JSON example from the original PLAN.md (spec version 0), trailing commas included.</summary>
    internal const string Version0Example = """
        {
          "Name": "CsvParsing",
          "Major": 0,
          "Minor": 0,
          "Patch": 1,
          "Released": false,
          "Classes": [
            {
              "Name": "ParsedEntity",
              "Properties": [
                {
                  "Class": "ParsedEntity",
                  "Name": "first_name",
                  "Required": false,
                  "DefaultValue": null,
                  "Type": "string",
                  "QuantityType": "Single",
                  "Nullable": true,
                  "Assembly": null,
                  "Attributes": [
                    {
                      "Arguments": [
                        {
                          "ArgumentFormat": "ValueLiteral",
                          "Name": null,
                          "Order": 0,
                          "Value": "first_name",
                          "Type": "string",
                          "QuantityType": "Single",
                          "Nullable": false,
                          "Assembly": null,
                          "Attributes": [],
                        }
                      ],
                      "Type": "CsvColumnAttribute",
                      "QuantityType": "Single",
                      "Nullable": false,
                      "Assembly": null,
                      "Attributes": []
                    }
                  ],
                },
                {
                  "Class": "ParsedEntity",
                  "Name": "tags",
                  "Type": "string",
                  "QuantityType": "NullableList",
                  "Nullable": false,
                  "Attributes": []
                }
              ],
              "Constructors": [],
              "Methods": [
                {
                  "Name": "Total",
                  "DelegateType": "Func",
                  "DelegateString": "() => 0",
                  "ReturnParameter": { "Type": "int", "QuantityType": "Single", "Nullable": false },
                  "Parameters": []
                }
              ],
              "BaseTypes": ["EntityBase", "IEntity"],
              "Assembly": null,
              "Attributes": [],
            }
          ],
          "Attributes": [],
        }
        """;
}
