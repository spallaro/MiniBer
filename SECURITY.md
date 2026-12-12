# Security Policy

## Supported versions

Security fixes go into the latest release only. Please update to the latest version of
[MiniBer on NuGet](https://www.nuget.org/packages/MiniBer) or of [miniber on npm](https://www.npmjs.com/package/miniber)
before reporting an issue. The two packages have the same version number and are released together.

## Reporting a vulnerability

Please do not open a public issue for a security problem. Report it privately through
[GitHub private vulnerability reporting](https://github.com/spallaro/MiniBer/security/advisories/new) instead.

Please include the package (NuGet or npm) and the affected version, what an attacker can do, and the data or the
ASN.1 module that shows it, with the options given to the library. You will get an answer within a few days.

MiniBer reads data and ASN.1 modules that may come from the outside. A security problem is, for example, data or a
module that makes the library never return, take memory or time out of proportion to its size beyond the limits it
was given, or fail with something other than the exceptions the documentation names. Data accepted with `RequireDer`
or `RequireCer` that is not valid DER or CER is one too, as the rules are there to refuse it.

By default the number of nodes of decoded data is not limited: for data from the outside, limit its size or pass
`maxNodes`, as the [guide](https://github.com/spallaro/MiniBer/wiki/Untrusted-data-and-errors) says. That is how the library works, not a vulnerability.

## Published advisories

The [security advisories](https://github.com/spallaro/MiniBer/security/advisories) list the vulnerabilities fixed so
far, with the affected and the fixed versions.
