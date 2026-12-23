/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using MiniBer.Schema;

namespace MiniBer.Generator
{
    /// <summary>
    /// Generates C# classes from the ASN.1 modules given as AdditionalFiles (*.asn, *.asn1).
    /// </summary>
    /// <remarks>
    /// The namespace is the MSBuild property MiniBerNamespace, or RootNamespace + ".Asn1"; each module
    /// gets a namespace below it. The generated classes decode and encode through MiniBer.Schema, with
    /// the module text embedded: no reflection, compatible with trimming and AOT.
    /// </remarks>
    [Generator(LanguageNames.CSharp)]
    public sealed class Asn1Generator : IIncrementalGenerator
    {
        private static readonly DiagnosticDescriptor SchemaError = new(
            "MBG001", "ASN.1 error", "{0}", "MiniBer", DiagnosticSeverity.Error, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor SchemaWarning = new(
            "MBG002", "ASN.1 construct not supported", "{0}", "MiniBer", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor GeneratorWarning = new(
            "MBG003", "ASN.1 type not generated", "{0}", "MiniBer", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor GeneratorFailure = new(
            "MBG900", "MiniBer generator failure", "The ASN.1 generator failed: {0}", "MiniBer", DiagnosticSeverity.Error, isEnabledByDefault: true);

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var files = context.AdditionalTextsProvider
                .Where(f => f.Path.EndsWith(".asn", StringComparison.OrdinalIgnoreCase) ||
                            f.Path.EndsWith(".asn1", StringComparison.OrdinalIgnoreCase))
                .Select((f, ct) => new AsnFile(f.Path, f.GetText(ct)?.ToString() ?? ""))
                .Collect();

            var ns = context.AnalyzerConfigOptionsProvider.Select((options, _) =>
            {
                if (options.GlobalOptions.TryGetValue("build_property.MiniBerNamespace", out var configured) &&
                    !string.IsNullOrWhiteSpace(configured))
                {
                    return configured.Trim();
                }
                if (options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var root) &&
                    !string.IsNullOrWhiteSpace(root))
                {
                    return root.Trim() + ".Asn1";
                }
                return "MiniBer.Generated";
            });

            context.RegisterSourceOutput(files.Combine(ns), (spc, input) => Execute(spc, input.Left, input.Right));
        }

        private sealed class AsnFile(string path, string text) : IEquatable<AsnFile>
        {
            public string Path { get; } = path;
            public string Text { get; } = text;

            public bool Equals(AsnFile? other) => other != null && other.Path == Path && other.Text == Text;
            public override bool Equals(object? obj) => Equals(obj as AsnFile);
            public override int GetHashCode() => Path.GetHashCode() ^ Text.GetHashCode();
        }

        private static void Execute(SourceProductionContext context, ImmutableArray<AsnFile> input, string rootNamespace)
        {
            if (input.IsDefaultOrEmpty) return;
            var files = input.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();

            try
            {
                // Each file alone first: syntax errors get the right file; module names locate later messages.
                var fileOfModule = new Dictionary<string, AsnFile>(StringComparer.Ordinal);
                bool failed = false;
                foreach (var file in files)
                {
                    try
                    {
                        foreach (var module in Asn1Schema.Parse(file.Text).Modules)
                        {
                            fileOfModule[module.Name] = file;
                        }
                    }
                    catch (Asn1SchemaException ex)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(SchemaError, At(file, ex.Line, ex.Column), ex.Message));
                        failed = true;
                    }
                }
                if (failed) return;

                Asn1Schema schema;
                try
                {
                    schema = Asn1Schema.Parse(files.Select(f => f.Text));
                }
                catch (Asn1SchemaException ex)
                {
                    var file = ex.ModuleName != null && fileOfModule.TryGetValue(ex.ModuleName, out var f) ? f : files[0];
                    context.ReportDiagnostic(Diagnostic.Create(SchemaError, At(file, ex.Line, ex.Column), ex.Message));
                    return;
                }

                foreach (var d in schema.Diagnostics)
                {
                    var location = d.ModuleName != null && fileOfModule.TryGetValue(d.ModuleName, out var f)
                        ? At(f, d.Line, d.Column)
                        : Location.None;
                    context.ReportDiagnostic(Diagnostic.Create(SchemaWarning, location, d.ToString()));
                }

                var emitter = new Emitter(schema, rootNamespace);
                List<(string, string)> sources;
                try
                {
                    sources = emitter.Emit(files.Select(f => f.Text).ToList()).ToList();
                }
                catch (Asn1SchemaException ex)
                {
                    // A type no class can be written for.
                    var file = ex.ModuleName != null && fileOfModule.TryGetValue(ex.ModuleName, out var f) ? f : files[0];
                    context.ReportDiagnostic(Diagnostic.Create(SchemaError, At(file, ex.Line, ex.Column), ex.Message));
                    return;
                }
                foreach (var (hint, source) in sources)
                {
                    context.AddSource(hint, SourceText.From(source, System.Text.Encoding.UTF8));
                }
                foreach (var warning in emitter.Warnings)
                {
                    context.ReportDiagnostic(Diagnostic.Create(GeneratorWarning, Location.None, warning));
                }
            }
            catch (Exception ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(GeneratorFailure, Location.None, ex.ToString()));
            }
        }

        /// <summary>
        /// The location of line and column (1-based) in a file.
        /// </summary>
        private static Location At(AsnFile file, int line, int column)
        {
            var text = SourceText.From(file.Text);
            int lineIndex = Math.Max(0, Math.Min(line - 1, text.Lines.Count - 1));
            var textLine = text.Lines[lineIndex];
            int offset = Math.Min(textLine.Start + Math.Max(0, column - 1), textLine.End);
            var position = text.Lines.GetLinePosition(offset);
            return Location.Create(file.Path, new TextSpan(offset, 0), new LinePositionSpan(position, position));
        }
    }
}
