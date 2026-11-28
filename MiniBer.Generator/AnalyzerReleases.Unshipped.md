; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
MBG001  | MiniBer  | Error    | ASN.1 error (syntax, unknown reference, invalid value)
MBG002  | MiniBer  | Warning  | ASN.1 construct not supported, or import from a module not given
MBG003  | MiniBer  | Warning  | ASN.1 type not generated
MBG900  | MiniBer  | Error    | Generator failure
