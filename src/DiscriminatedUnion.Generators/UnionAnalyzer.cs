// Copyright (C) 2026 LumineProject
// SPDX-License-Identifier: GPL-3.0-or-only

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Immutable;
using System.Linq;

namespace Lumine.DiscriminatedUnion.Generators;

/// <summary>
/// Models for analyzed union data. Designed to be cacheable (Equatable).
/// </summary>
public enum CaseStorageKind {
	/// <summary>Value type that is unmanaged — stored in FieldOffset(0) overlay.</summary>
	UnmanagedValue,

	/// <summary>Value type containing references — boxed into object field.</summary>
	ManagedValue,

	/// <summary>Reference type — stored in object field.</summary>
	Reference,

	/// <summary>No data (unit case).</summary>
	Unit
}

public readonly struct UnionCaseModel(string name, string fullTypeName, CaseStorageKind storageKind, bool isReadOnly, int sizeHint) : IEquatable<UnionCaseModel> {
	public readonly string Name = name;
	public readonly string FullTypeName = fullTypeName;
	public readonly CaseStorageKind StorageKind = storageKind;
	public readonly bool IsReadOnly = isReadOnly;
	public readonly int SizeHint = sizeHint; // 0 if unknown/reference

	public bool Equals(UnionCaseModel other)
		=> Name == other.Name
		&& FullTypeName == other.FullTypeName
		&& StorageKind == other.StorageKind
		&& IsReadOnly == other.IsReadOnly
		&& SizeHint == other.SizeHint;

	public override bool Equals(object? obj) => obj is UnionCaseModel m && Equals(m);
	public override int GetHashCode() {
		unchecked {
			int h = 17;
			h = h * 31 + (Name?.GetHashCode() ?? 0);
			h = h * 31 + (FullTypeName?.GetHashCode() ?? 0);
			h = h * 31 + (int)StorageKind;
			h = h * 31 + IsReadOnly.GetHashCode();
			h = h * 31 + SizeHint;
			return h;
		}
	}
}

public readonly struct UnionModel(
	string ns,
	string typeName,
	string fullTypeName,
	bool isReadOnlyStruct,
	string accessibility,
	ImmutableArray<UnionCaseModel> cases,
	ImmutableArray<string> containingTypes) : IEquatable<UnionModel> {

	public readonly string Namespace = ns;
	public readonly string TypeName = typeName;
	public readonly string FullTypeName = fullTypeName;
	public readonly bool IsReadOnlyStruct = isReadOnlyStruct;
	public readonly string Accessibility = accessibility;
	public readonly ImmutableArray<UnionCaseModel> Cases = cases;
	public readonly ImmutableArray<string> ContainingTypes = containingTypes; // for nested types

	public bool Equals(UnionModel other)
		=> Namespace == other.Namespace
		&& TypeName == other.TypeName
		&& FullTypeName == other.FullTypeName
		&& IsReadOnlyStruct == other.IsReadOnlyStruct
		&& Accessibility == other.Accessibility
		&& Cases.SequenceEqual(other.Cases)
		&& ContainingTypes.SequenceEqual(other.ContainingTypes);

	public override bool Equals(object? obj) => obj is UnionModel m && Equals(m);
	public override int GetHashCode() {
		unchecked {
			int h = 17;
			h = h * 31 + (Namespace?.GetHashCode() ?? 0);
			h = h * 31 + (TypeName?.GetHashCode() ?? 0);
			h = h * 31 + IsReadOnlyStruct.GetHashCode();
			foreach (var c in Cases) h = h * 31 + c.GetHashCode();
			return h;
		}
	}
}

/// <summary>
/// Analyzes syntax and semantic model to produce <see cref="UnionModel"/>.
/// </summary>
public static class UnionAnalyzer {
	private const string UnionCaseAttributeName = "Lumine.DiscriminatedUnion.Attributes.UnionCaseAttribute";
	private const string UnionCaseUnitAttributeName = "Lumine.DiscriminatedUnion.Attributes.UnionCaseUnitAttribute";

	public static bool IsUnionCandidate(SyntaxNode node) {
		return node is StructDeclarationSyntax sds
			&& sds.Modifiers.Any(SyntaxKind.PartialKeyword)
			&& sds.AttributeLists.Count > 0;
	}

	public static UnionModel? Analyze(GeneratorAttributeSyntaxContext ctx, System.Threading.CancellationToken ct) {
		if (ctx.TargetSymbol is not INamedTypeSymbol symbol)
			return null;

		if (symbol.TypeKind != TypeKind.Struct)
			return null;

		var cases = ImmutableArray.CreateBuilder<UnionCaseModel>();

		foreach (var attr in symbol.GetAttributes()) {
			ct.ThrowIfCancellationRequested();

			var attrClass = attr.AttributeClass?.ToDisplayString();

			if (attrClass == UnionCaseAttributeName) {
				if (attr.ConstructorArguments.Length < 2)
					continue;

				var caseName = attr.ConstructorArguments[0].Value as string;
				if (string.IsNullOrWhiteSpace(caseName))
					continue;

				if (attr.ConstructorArguments[1].Value is not ITypeSymbol typeSymbol)
					continue;

				bool isReadOnly = false;
				foreach (var named in attr.NamedArguments) {
					if (named.Key == "ReadOnly" && named.Value.Value is bool b)
						isReadOnly = b;
				}

				var storageKind = ClassifyStorage(typeSymbol);
				var fullTypeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				int sizeHint = EstimateSize(typeSymbol);

				cases.Add(new UnionCaseModel(caseName!, fullTypeName, storageKind, isReadOnly, sizeHint));
			}
			else if (attrClass == UnionCaseUnitAttributeName) {
				if (attr.ConstructorArguments.Length < 1)
					continue;

				var caseName = attr.ConstructorArguments[0].Value as string;
				if (string.IsNullOrWhiteSpace(caseName))
					continue;

				cases.Add(new UnionCaseModel(caseName!, "", CaseStorageKind.Unit, true, 0));
			}
		}

		if (cases.Count == 0)
			return null;

		bool isReadOnlyStruct = symbol.IsReadOnly;

		string ns = symbol.ContainingNamespace.IsGlobalNamespace
			? ""
			: symbol.ContainingNamespace.ToDisplayString();

		string accessibility = symbol.DeclaredAccessibility switch {
			Accessibility.Public => "public",
			Accessibility.Internal => "internal",
			Accessibility.Private => "private",
			Accessibility.Protected => "protected",
			Accessibility.ProtectedOrInternal => "protected internal",
			Accessibility.ProtectedAndInternal => "private protected",
			_ => "internal"
		};

		// Handle nested types
		var containingTypes = ImmutableArray.CreateBuilder<string>();
		var outer = symbol.ContainingType;
		while (outer != null) {
			var outerAccessibility = outer.DeclaredAccessibility switch {
				Accessibility.Public => "public",
				Accessibility.Internal => "internal",
				Accessibility.Private => "private",
				Accessibility.Protected => "protected",
				Accessibility.ProtectedOrInternal => "protected internal",
				Accessibility.ProtectedAndInternal => "private protected",
				_ => "internal"
			};

			var outerKind = outer.IsValueType ? "struct" : "class";
			var outerReadonly = outer.IsReadOnly ? "readonly " : "";
			containingTypes.Add($"{outerAccessibility} partial {outerReadonly}{outerKind} {outer.Name}");
			outer = outer.ContainingType;
		}
		containingTypes.Reverse();

		return new UnionModel(
			ns,
			symbol.Name,
			symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
			isReadOnlyStruct,
			accessibility,
			cases.ToImmutable(),
			containingTypes.ToImmutable());
	}

	private static CaseStorageKind ClassifyStorage(ITypeSymbol type) {
		if (type.IsReferenceType)
			return CaseStorageKind.Reference;

		if (type.IsUnmanagedType)
			return CaseStorageKind.UnmanagedValue;

		// Value type but contains references (e.g., struct with string field)
		return CaseStorageKind.ManagedValue;
	}

	private static int EstimateSize(ITypeSymbol type) {
		// For well-known primitives, return exact sizes
		switch (type.SpecialType) {
			case SpecialType.System_Boolean: return 1;
			case SpecialType.System_Byte: return 1;
			case SpecialType.System_SByte: return 1;
			case SpecialType.System_Int16: return 2;
			case SpecialType.System_UInt16: return 2;
			case SpecialType.System_Char: return 2;
			case SpecialType.System_Int32: return 4;
			case SpecialType.System_UInt32: return 4;
			case SpecialType.System_Single: return 4;
			case SpecialType.System_Int64: return 8;
			case SpecialType.System_UInt64: return 8;
			case SpecialType.System_Double: return 8;
			case SpecialType.System_Decimal: return 16;
			case SpecialType.System_DateTime: return 8;
		}

		if (type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::System.Guid")
			return 16;

		return 0; // unknown
	}
}