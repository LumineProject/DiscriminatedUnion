// Copyright (C) 2026 LumineProject
// SPDX-License-Identifier: GPL-3.0-or-only

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lumine.DiscriminatedUnion.Generators;

[Generator(LanguageNames.CSharp)]
public sealed class UnionGenerator : IIncrementalGenerator {
	public void Initialize(IncrementalGeneratorInitializationContext context) {
		// 1. Filter: partial structs with our attributes
		var unions = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				"Lumine.DiscriminatedUnion.Attributes.UnionCaseAttribute",
				predicate: static (node, ct) => node is StructDeclarationSyntax or ClassDeclarationSyntax,
				transform: static (ctx, ct) => UnionAnalyzer.Analyze(ctx, ct))
			.Where(static m => m.HasValue)
			.Select(static (m, _) => m!.Value)
			.Collect();

		// Also collect UnionCaseUnit
		var unitUnions = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				"Lumine.DiscriminatedUnion.Attributes.UnionCaseUnitAttribute",
				predicate: static (node, ct) => node is StructDeclarationSyntax or ClassDeclarationSyntax,
				transform: static (ctx, ct) => UnionAnalyzer.Analyze(ctx, ct))
			.Where(static m => m.HasValue)
			.Select(static (m, _) => m!.Value)
			.Collect();

		// Merge and deduplicate by FullTypeName
		var merged = unions.Combine(unitUnions);

		context.RegisterSourceOutput(merged, static (spc, pair) => {
			var all = new System.Collections.Generic.Dictionary<string, UnionModel>();

			foreach (var m in pair.Left) {
				all[m.FullTypeName] = m;
			}

			// If a struct has both UnionCase and UnionCaseUnit attributes,
			// the Analyze method already collects all attributes from the symbol,
			// so both collections should produce identical models for the same struct.
			foreach (var m in pair.Right) {
				if (!all.ContainsKey(m.FullTypeName))
					all[m.FullTypeName] = m;
			}

			foreach (var kvp in all) {
				var model = kvp.Value;
				var source = UnionEmitter.Emit(model);
				var hintName = model.FullTypeName
					.Replace("global::", "")
					.Replace("::", ".")
					.Replace("<", "_")
					.Replace(">", "_")
					.Replace(",", "_")
					.Replace(" ", "");
				spc.AddSource($"{hintName}.g.cs", source);
			}
		});
	}
}