using System.Reflection;
using System.Reflection.Emit;
using BuildingOperations.Modules.Billing;
using BuildingOperations.Modules.Identity;
using BuildingOperations.Modules.Maintenance;
using BuildingOperations.Modules.Occupancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class ModuleBoundaryTests
{
    private static readonly Assembly Backend = typeof(Program).Assembly;
    private static readonly Dictionary<string, HashSet<Type>> Imports = new(StringComparer.Ordinal)
    {
        ["Identity"] = [],
        ["Properties"] = [typeof(LeaseRules), typeof(MeterReadQueries), typeof(ReadingView)],
        ["Occupancy"] = [typeof(PersonRequest), typeof(UpdatePersonRequest), typeof(PersonCreatedResponse)],
        ["Maintenance"] = [typeof(LeaseRules)],
        ["Billing"] = [typeof(LeaseRules)],
        ["Communications"] = [],
        ["Dashboards"] = []
    };
    private static readonly Dictionary<ushort, OpCode> Instructions = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(instruction => unchecked((ushort)instruction.Value));

    [Fact]
    public void MvcControllersBelongToDeclaredModulesAndUseTheControllerApiStyle()
    {
        var parts = new ApplicationPartManager();
        parts.ApplicationParts.Add(new AssemblyPart(Backend));
        parts.FeatureProviders.Add(new ControllerFeatureProvider());
        var feature = new ControllerFeature();
        parts.PopulateFeature(feature);

        Assert.NotEmpty(feature.Controllers);
        Assert.All(feature.Controllers, controller =>
        {
            Assert.True(typeof(ControllerBase).IsAssignableFrom(controller), controller.FullName);
            Assert.True(controller.IsDefined(typeof(ApiControllerAttribute), inherit: true), controller.FullName);
            Assert.True(Imports.ContainsKey(ModuleName(controller) ?? ""), controller.FullName);
        });
        Assert.Equal(Imports.Keys.Order(), feature.Controllers.Select(ModuleName).Distinct().Order());
    }

    [Fact]
    public void CompiledModuleDependenciesUseOnlyDocumentedImportsAndNeverOtherControllers()
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in Backend.GetTypes().Where(type => ModuleName(type) is not null))
        {
            var module = ModuleName(source)!;
            Assert.True(Imports.ContainsKey(module), $"Undeclared module: {source.FullName}");
            foreach (var target in ReferencedTypes(source).SelectMany(ExpandType).Distinct())
            {
                if (target.Assembly != Backend || ModuleName(target) is not { } targetModule) continue;
                var targetOwner = Owner(target);
                if (typeof(ControllerBase).IsAssignableFrom(targetOwner) && targetOwner != Owner(source))
                    violations.Add($"{Owner(source).FullName} references controller {targetOwner.FullName}");
                else if (targetModule != module && !Imports[module].Contains(target))
                    violations.Add($"{Owner(source).FullName} imports undeclared {target.FullName}");
            }
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void FinancialCalculationAndWorkTransitionsRemainIndependentOfWebAndSqlAdapters()
    {
        foreach (var rule in new[] { typeof(BillingCalculator), typeof(WorkOrderRules) })
        {
            var types = Backend.GetTypes().Where(type => Owner(type) == rule);
            var dependencies = types.SelectMany(ReferencedTypes).SelectMany(ExpandType).Distinct();
            Assert.DoesNotContain(dependencies, type =>
                type.Namespace?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true ||
                type.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true ||
                type.Namespace?.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal) == true ||
                type.Namespace?.StartsWith("System.Net.Http", StringComparison.Ordinal) == true ||
                type == typeof(BuildingOperations.Shared.OperationsDbContext));
        }
    }

    private static string? ModuleName(Type type)
    {
        const string prefix = "BuildingOperations.Modules.";
        return type.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true
            ? type.Namespace[prefix.Length..].Split('.')[0] : null;
    }

    private static Type Owner(Type type)
    {
        while (type.DeclaringType is { } parent) type = parent;
        return type;
    }

    private static IEnumerable<Type> ExpandType(Type type)
    {
        if (type.IsGenericParameter) yield break;
        if (type.HasElementType)
        {
            foreach (var item in ExpandType(type.GetElementType()!)) yield return item;
            yield break;
        }
        yield return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        foreach (var argument in type.GenericTypeArguments)
            foreach (var item in ExpandType(argument)) yield return item;
    }

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        if (type.BaseType is { } parent) yield return parent;
        foreach (var contract in type.GetInterfaces()) yield return contract;
        foreach (var field in type.GetFields(flags)) yield return field.FieldType;
        var methods = type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags));
        foreach (var method in methods)
        {
            if (method is MethodInfo info) yield return info.ReturnType;
            foreach (var parameter in method.GetParameters()) yield return parameter.ParameterType;
            if (method.GetMethodBody() is not { } body) continue;
            foreach (var local in body.LocalVariables) yield return local.LocalType;
            foreach (var reference in InstructionTypes(method, body.GetILAsByteArray() ?? [])) yield return reference;
        }
    }

    private static IEnumerable<Type> InstructionTypes(MethodBase method, byte[] code)
    {
        // Inspect operands, not raw token-shaped bytes; include generated async/lambda bodies.
        for (var position = 0; position < code.Length;)
        {
            ushort value = code[position++];
            if (value == 0xfe) value = (ushort)(0xfe00 | code[position++]);
            var operand = Instructions[value].OperandType;
            if (operand is OperandType.InlineField or OperandType.InlineMethod or
                OperandType.InlineTok or OperandType.InlineType)
            {
                var member = method.Module.ResolveMember(BitConverter.ToInt32(code, position),
                    method.DeclaringType?.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
                if (member is Type referenced) yield return referenced;
                else if (member?.DeclaringType is { } declaring) yield return declaring;
                if (member is MethodInfo called && called.IsGenericMethod)
                    foreach (var argument in called.GetGenericArguments()) yield return argument;
            }
            position += operand switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => checked(4 + BitConverter.ToInt32(code, position) * 4),
                OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI or
                OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString or
                OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => 4,
                _ => throw new InvalidOperationException($"Unsupported IL operand {operand} in {method}.")
            };
        }
    }
}
