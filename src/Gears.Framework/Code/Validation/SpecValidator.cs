using System.Text.RegularExpressions;

namespace Gears.Code;

/// <summary>
/// Checks a spec before code is generated and reports every problem as a
/// <see cref="CodeDiagnostic"/> with a <see cref="CodeDiagnostic.SpecPath"/>, instead of stopping
/// at the first like the generator does. It runs the generator's own checks on each part
/// (identifiers, types, attributes, expressions), so a spec that validates without errors
/// generates; the problems use the same codes as <see cref="CodeSpecException.Id"/>. On top of
/// that it finds what only shows up across elements: duplicate names, members named like
/// their type, and unresolvable types.
/// </summary>
public static partial class SpecValidator
{
    /// <summary>Validates <paramref name="assembly"/>. Links it first.</summary>
    public static CodeResult Validate(CodeAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var run = new Run(assembly);
        run.ValidateAssembly();
        return new CodeResult(run.Diagnostics);
    }

    [GeneratedRegex(@"^(net\d+\.\d+(-[a-z]+[\d.]*)?|netstandard\d\.\d|netcoreapp\d\.\d|net\d{2,3})$")]
    private static partial Regex TargetFrameworkPattern();

    private sealed class Run
    {
        private readonly CodeAssembly _assembly;
        private readonly CodeGenerationContext _context;
        private readonly HashSet<string> _declaredNames;

        internal Run(CodeAssembly assembly)
        {
            _assembly = assembly.Link();
            _context = CodeGenerationContext.For(assembly);
            _declaredNames = CodeGenerationContext.DeclaredNames(assembly).Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        }

        internal List<CodeDiagnostic> Diagnostics { get; } = [];

        #region Reporting
        private void Report(string id, CodeDiagnosticSeverity severity, string message, string? path)
            => Diagnostics.Add(new CodeDiagnostic(id, severity, message, path));

        private void Error(string id, string message, string? path) => Report(id, CodeDiagnosticSeverity.Error, message, path);

        private void Warning(string id, string message, string? path) => Report(id, CodeDiagnosticSeverity.Warning, message, path);

        /// <summary>Runs a generator check and turns its exception into an error at <paramref name="path"/>.</summary>
        private T? Check<T>(string path, Func<T> check)
        {
            try
            {
                return check();
            }
            catch (CodeSpecException e)
            {
                Error(e.Id, e.Message, path);
                return default;
            }
        }

        private void Check(string path, Action check)
            => Check<object?>(path, () => { check(); return null; });
        #endregion

        internal void ValidateAssembly()
        {
            if (_assembly.SpecVersion > CodeAssembly.CurrentSpecVersion)
                Error(CodeDiagnosticIds.UnsupportedSpecVersion,
                    $"SpecVersion {_assembly.SpecVersion} is newer than this library supports ({CodeAssembly.CurrentSpecVersion}).", "SpecVersion");

            if (string.IsNullOrWhiteSpace(_assembly.Name))
                Error(CodeDiagnosticIds.InvalidNamespace, "The assembly needs a Name.", "Name");
            else if (_assembly.RootNamespace is null && !IdentifierRules.IsValidNamespace(_assembly.Name))
                Error(CodeDiagnosticIds.InvalidNamespace,
                    $"Name '{_assembly.Name}' is also the root namespace, so it must be a valid namespace. Set RootNamespace to use another.", "Name");
            if (_assembly.RootNamespace is not null && !IdentifierRules.IsValidNamespace(_assembly.RootNamespace))
                Error(CodeDiagnosticIds.InvalidNamespace, $"RootNamespace '{_assembly.RootNamespace}' isn't a valid namespace.", "RootNamespace");

            if (_assembly.TargetFrameworks.Count == 0)
                Error(CodeDiagnosticIds.InvalidTargetFramework, "The assembly needs at least one target framework.", "TargetFrameworks");
            for (var i = 0; i < _assembly.TargetFrameworks.Count; i++)
            {
                if (!TargetFrameworkPattern().IsMatch(_assembly.TargetFrameworks[i] ?? string.Empty))
                    Warning(CodeDiagnosticIds.InvalidTargetFramework,
                        $"'{_assembly.TargetFrameworks[i]}' doesn't look like a target framework moniker such as net10.0.", $"TargetFrameworks[{i}]");
            }

            for (var i = 0; i < _assembly.Usings.Count; i++)
            {
                if (!IdentifierRules.IsValidNamespace(_assembly.Usings[i]))
                    Error(CodeDiagnosticIds.InvalidNamespace, $"Using '{_assembly.Usings[i]}' isn't a valid namespace.", $"Usings[{i}]");
            }

            for (var i = 0; i < _assembly.References.Count; i++)
                ValidateReference(_assembly.References[i], $"References[{i}]");

            if (_assembly.SourceNameAttribute is not null)
                Check("SourceNameAttribute", () => _context.AttributeName(_assembly.SourceNameAttribute));

            ValidateAttributes(_assembly.Attributes, "Attributes");
            ValidateDuplicateTypes();

            for (var i = 0; i < _assembly.Interfaces.Count; i++)
                ValidateStructured(_assembly.Interfaces[i], $"Interfaces[{i}]", isInterface: true);
            for (var i = 0; i < _assembly.Classes.Count; i++)
                ValidateClass(_assembly.Classes[i], $"Classes[{i}]");
            for (var i = 0; i < _assembly.Enums.Count; i++)
                ValidateEnum(_assembly.Enums[i], $"Enums[{i}]");
        }

        private void ValidateReference(CodeReference reference, string path)
        {
            var missing = reference switch
            {
                CodePackageReference p when string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Version) => "an Id and a Version",
                CodeProjectReference p when string.IsNullOrWhiteSpace(p.Path) => "a Path",
                CodeAssemblyReference a when string.IsNullOrWhiteSpace(a.Name) => "a Name",
                CodeFrameworkReference f when string.IsNullOrWhiteSpace(f.Name) => "a Name",
                _ => null
            };
            if (missing is not null)
                Error(CodeDiagnosticIds.InvalidReference, $"The reference needs {missing}.", path);
        }

        private void ValidateDuplicateTypes()
        {
            var types = _assembly.Interfaces.Select((t, i) => (Type: (CodeTypeDefinition)t, Path: $"Interfaces[{i}]"))
                .Concat(_assembly.Classes.Select((t, i) => (Type: (CodeTypeDefinition)t, Path: $"Classes[{i}]")))
                .Concat(_assembly.Enums.Select((t, i) => (Type: (CodeTypeDefinition)t, Path: $"Enums[{i}]")));

            var named = types
                .Select(t => (t.Path, Name: IdentifierRules.TryToPascalCase(t.Type.Name, out var name) ? name : null, Namespace: t.Type.Namespace ?? _assembly.GetRootNamespace()))
                .Where(t => t.Name is not null);
            foreach (var group in named.GroupBy(t => $"{t.Namespace}.{t.Name}", StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                var first = group.First();
                foreach (var duplicate in group.Skip(1))
                    Error(CodeDiagnosticIds.DuplicateTypeName,
                        $"'{group.Key}' is already declared at {first.Path}.", duplicate.Path);
            }
        }

        #region Types
        private string? ValidateTypeHeader(CodeTypeDefinition type, string path)
        {
            var name = Check($"{path}.Name", () => CodeIdentifier.ToPascalIdentifier(type.Name));
            if (type.Namespace is not null && !IdentifierRules.IsValidNamespace(type.Namespace))
                Error(CodeDiagnosticIds.InvalidNamespace, $"Namespace '{type.Namespace}' isn't a valid namespace.", $"{path}.Namespace");
            ValidateAttributes(type.Attributes, $"{path}.Attributes");
            return name;
        }

        private void ValidateStructured(CodeStructuredType type, string path, bool isInterface)
        {
            var typeName = ValidateTypeHeader(type, path);

            for (var i = 0; i < type.BaseInterfaces.Count; i++)
                ValidateTypeRef(type.BaseInterfaces[i], $"{path}.BaseInterfaces[{i}]");

            List<(string Name, string Path, bool IsMethod)> members = [];
            for (var i = 0; i < type.Properties.Count; i++)
            {
                var name = ValidateProperty(type.Properties[i], $"{path}.Properties[{i}]", isInterface);
                if (name is not null)
                    members.Add((name, $"{path}.Properties[{i}]", false));
            }

            if (type is CodeClass codeClass)
            {
                for (var i = 0; i < codeClass.Methods.Count; i++)
                {
                    var name = ValidateMethod(codeClass.Methods[i], $"{path}.Methods[{i}]");
                    if (name is not null)
                        members.Add((name, $"{path}.Methods[{i}]", true));
                }
            }

            ValidateMemberNames(members, typeName);
        }

        private void ValidateMemberNames(List<(string Name, string Path, bool IsMethod)> members, string? typeName)
        {
            foreach (var group in members.GroupBy(m => m.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                // Methods may overload each other; a property can't share a name with anything.
                if (group.All(m => m.IsMethod))
                    continue;
                var first = group.First();
                foreach (var duplicate in group.Skip(1))
                    Error(CodeDiagnosticIds.DuplicateMemberName, $"'{group.Key}' is already used by {first.Path}.", duplicate.Path);
            }

            if (typeName is null)
                return;
            foreach (var member in members.Where(m => string.Equals(m.Name, typeName, StringComparison.Ordinal)))
                Error(CodeDiagnosticIds.MemberNameMatchesType, $"Member '{member.Name}' can't have the same name as its type.", member.Path);
        }

        private void ValidateClass(CodeClass codeClass, string path)
        {
            ValidateStructured(codeClass, path, isInterface: false);
            if (codeClass.BaseClass is not null)
                ValidateTypeRef(codeClass.BaseClass, $"{path}.BaseClass");
            Check($"{path}.Modifiers", () => CodeClassExtensions.Validate(codeClass));

            for (var i = 0; i < codeClass.Constructors.Count; i++)
            {
                var constructor = codeClass.Constructors[i];
                var constructorPath = $"{path}.Constructors[{i}]";
                ValidateAttributes(constructor.Attributes, $"{constructorPath}.Attributes");
                if (constructor.Initializer is { } initializer)
                    for (var a = 0; a < initializer.Arguments.Count; a++)
                    {
                        var argument = initializer.Arguments[a];
                        Check($"{constructorPath}.Initializer.Arguments[{a}]",
                            () => CodeGenerationContext.ParseExpressionChecked(argument, $"initializer argument {a}"));
                    }
                for (var j = 0; j < constructor.Parameters.Count; j++)
                {
                    var parameter = constructor.Parameters[j];
                    var parameterPath = $"{constructorPath}.Parameters[{j}]";
                    var name = ValidateParameter(parameter, parameterPath);
                    if (name is null || constructor.IsPassedToInitializer(parameter))
                        continue;
                    var pascal = IdentifierRules.TryToPascalCase(parameter.Name, out var p) ? p : name;
                    var matches = codeClass.Properties.Any(prop =>
                        IdentifierRules.TryToPascalCase(prop.Name, out var propName)
                        && string.Equals(propName, pascal, StringComparison.OrdinalIgnoreCase));
                    if (!matches)
                        Error(CodeDiagnosticIds.InvalidConstructor,
                            $"Constructor parameter '{parameter.Name}' matches no property of '{codeClass.Name}' and isn't passed to the initializer.", parameterPath);
                }
            }
        }

        private void ValidateEnum(CodeEnum codeEnum, string path)
        {
            ValidateTypeHeader(codeEnum, path);
            Check($"{path}.UnderlyingType", () => CodeEnumExtensions.ValidateUnderlyingType(codeEnum));

            List<(string Name, string Path, bool IsMethod)> members = [];
            for (var i = 0; i < codeEnum.Members.Count; i++)
            {
                var memberPath = $"{path}.Members[{i}]";
                var name = Check($"{memberPath}.Name", () => CodeIdentifier.ToPascalIdentifier(codeEnum.Members[i].Name));
                ValidateAttributes(codeEnum.Members[i].Attributes, $"{memberPath}.Attributes");
                if (name is not null)
                    members.Add((name, memberPath, false));
            }
            ValidateMemberNames(members, typeName: null);
        }
        #endregion

        #region Members
        private string? ValidateProperty(CodeProperty property, string path, bool isInterface)
        {
            var name = Check($"{path}.Name", () => CodeIdentifier.ToPascalIdentifier(property.Name));
            ValidateValueType(property.Type, $"{path}.Type");
            ValidateAttributes(property.Attributes, $"{path}.Attributes");

            if (isInterface)
            {
                if (property.Required)
                    Warning(CodeDiagnosticIds.IgnoredOnInterface, "Required is ignored on interface properties.", $"{path}.Required");
                if (property.DefaultValue is not null)
                    Warning(CodeDiagnosticIds.IgnoredOnInterface, "DefaultValue is ignored on interface properties.", $"{path}.DefaultValue");
                return name;
            }

            if (property.Required && property.Accessors == CodePropertyAccessors.GetOnly)
                Error(CodeDiagnosticIds.RequiredWithoutSetter, $"Property '{property.Name}' is required, so it needs a set or init accessor.", $"{path}.Accessors");
            if (property.DefaultValue is not null)
                Check($"{path}.DefaultValue", () => CodeGenerationContext.ParseExpressionChecked(property.DefaultValue, $"default value of '{property.Name}'"));
            return name;
        }

        private string? ValidateMethod(CodeMethod method, string path)
        {
            var name = Check($"{path}.Name", () => CodeIdentifier.ToPascalIdentifier(method.Name));
            if (method.ReturnType is not null)
                ValidateTypeRef(method.ReturnType, $"{path}.ReturnType");
            ValidateAttributes(method.Attributes, $"{path}.Attributes");
            for (var i = 0; i < method.Parameters.Count; i++)
                ValidateParameter(method.Parameters[i], $"{path}.Parameters[{i}]");

            if (!method.RequiresImplementation)
            {
                if (method.ReturnType is not null || method.Asynchronous)
                    Error(CodeDiagnosticIds.InvalidMethod, $"Method '{method.Name}' returns a value, so it must set RequiresImplementation.", $"{path}.RequiresImplementation");
                if (method.Parameters.Any(p => p.Modifier == CodeParameterModifier.Out))
                    Error(CodeDiagnosticIds.InvalidMethod, $"Method '{method.Name}' has out parameters, so it must set RequiresImplementation.", $"{path}.RequiresImplementation");
            }
            return name;
        }

        private string? ValidateParameter(CodeParameter parameter, string path)
        {
            var name = Check($"{path}.Name", () => CodeIdentifier.ToCamelIdentifier(parameter.Name));
            ValidateValueType(parameter.Type, $"{path}.Type");
            ValidateAttributes(parameter.Attributes, $"{path}.Attributes");
            if (parameter.DefaultValue is not null)
                Check($"{path}.DefaultValue", () => CodeGenerationContext.ParseExpressionChecked(parameter.DefaultValue, $"default value of parameter '{parameter.Name}'"));
            return name;
        }

        private void ValidateAttributes(List<CodeAttribute> attributes, string path)
        {
            for (var i = 0; i < attributes.Count; i++)
            {
                var attribute = attributes[i];
                var attributePath = $"{path}[{i}]";
                Check($"{attributePath}.Type", () => _context.AttributeName(attribute.Type));
                for (var j = 0; j < attribute.Arguments.Count; j++)
                {
                    var argument = attribute.Arguments[j];
                    Check($"{attributePath}.Arguments[{j}]", () => argument.GetAttributeArgumentSyntax(_context));
                }
            }
        }
        #endregion

        #region Type references
        /// <summary>A type a value can have: anything but <c>void</c>.</summary>
        private void ValidateValueType(CodeTypeRef type, string path)
        {
            if (type.IsKeyword && type.Name == "void")
                Error(CodeDiagnosticIds.InvalidTypeReference, "A property or parameter can't be void.", path);
            else
                ValidateTypeRef(type, path);
        }

        private void ValidateTypeRef(CodeTypeRef type, string path)
        {
            if (Check(path, () => _context.Type(type)) is null)
                return;
            if (_assembly.Usings.Count > 0)
                return;

            var unresolved = type.SelfAndDescendants()
                .Where(t => !t.IsArray && t.Namespace is null && !t.IsKeyword && t.Name is not null && !_declaredNames.Contains(t.Name))
                .Select(t => t.Name!)
                .Distinct(StringComparer.Ordinal);
            foreach (var name in unresolved)
                Warning(CodeDiagnosticIds.UnresolvedTypeReference,
                    $"Type '{name}' has no namespace and isn't declared in the spec. Set its Namespace or add a Using.", path);
        }
        #endregion
    }
}
