// Copyright (C) 2026 LumineProject
// SPDX-License-Identifier: GPL-3.0-or-only

using System;

namespace Lumine.DiscriminatedUnion.Attributes;

/// <summary>
/// Marks a partial struct as a discriminated union and defines a case.
/// Apply multiple times to define all cases.
/// </summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class UnionCaseAttribute(string name, Type type) : Attribute {
	/// <summary>
	/// The name of this union case (used for property/method names).
	/// </summary>
	public string Name { get; } = name;

	/// <summary>
	/// The type stored in this union case.
	/// </summary>
	public Type Type { get; } = type;

	/// <summary>
	/// If true, the generated property for this case will be read-only (no setter).
	/// </summary>
	public bool ReadOnly { get; set; }
}

/// <summary>
/// Marks a case that carries no data (unit case).
/// </summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class UnionCaseUnitAttribute(string name) : Attribute {
	public string Name { get; } = name;
}

/// <summary>
/// Marks the union type as immutable. Case properties will not have setters.
/// Applicable to both structs and classes.
/// </summary>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class UnionImmutableAttribute : Attribute { }
