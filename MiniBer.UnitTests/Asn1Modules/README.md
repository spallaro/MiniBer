# ASN.1 modules from RFCs

Test data: ASN.1 modules extracted unmodified from RFCs (only the page headers and footers of the RFC text removed). They are **not** covered by the MIT license of MiniBer: each file keeps the notice required by the copyright policy of its RFC.

| File | RFC | Published | Policy | Notice in the file |
|------|-----|-----------|--------|--------------------|
| `SNMPv2-PDU.asn` | [RFC 3416](https://www.rfc-editor.org/rfc/rfc3416.txt) | December 2002 | RFC 2026: copies allowed "provided that the above copyright notice and this paragraph are included" | The Full Copyright Statement of the RFC |
| `KerberosV5Spec2.asn` | [RFC 4120](https://www.rfc-editor.org/rfc/rfc4120.txt) | July 2005 | BCP 78 (RFC 3978): code grant of section 3.3(a)(E) | Abbreviated notice of section 5.6(a) |
| `Lightweight-Directory-Access-Protocol-V3.asn` | [RFC 4511](https://www.rfc-editor.org/rfc/rfc4511.txt) | June 2006 | BCP 78 (RFC 3978) | Section 5.6(a) notice, already in the module |
| `PKIX1Explicit88.asn`, `PKIX1Implicit88.asn` | [RFC 5280](https://www.rfc-editor.org/rfc/rfc5280.txt) | May 2008 | BCP 78 (RFC 3978, updated by RFC 4748: IETF Trust) | Abbreviated notice of section 5.6(a) |
| `CryptographicMessageSyntax2004.asn`, `AttributeCertificateVersion1.asn` | [RFC 5652](https://www.rfc-editor.org/rfc/rfc5652.txt) | September 2009 | IETF Trust Legal Provisions: Code Components under the Revised BSD License | BSD license legend of TLP section 6.d (allowed by section 4.e) |
| The fifteen modules in `Rfc5912/` | [RFC 5912](https://www.rfc-editor.org/rfc/rfc5912.txt) | June 2010 | IETF Trust Legal Provisions: Code Components under the Revised BSD License | BSD license legend of TLP section 6.d (allowed by section 4.e) |

Notes:

* For RFCs published between March 2005 and November 10, 2008 (4120, 4511, 5280), the IETF Trust FAQ (https://trustee.ietf.org/about/faq/) reads the RFC 3978 section 3.3(a)(E) grant as allowing code components to be "used, copied, distributed and modified in any manner", with the abbreviated notices of RFC 3978 section 5.6. The grant is formally made to the IETF, and the FAQ says it can't give definitive advice.
* RFC 5912 says it may contain material published before November 10, 2008, whose authors may not have allowed modifications outside the IETF Standards Process: its modules are here unmodified. They are in a folder of their own because they define again, with information objects, what the RFC 5280 modules define, and are read as a set of their own (`Rfc5912Tests.cs`).
* "ASN.1 modules" are listed among the Code Components by the IETF Trust (Code Components list 3.0).
* No patent license is granted by any of these policies. The names of the Internet Society, IETF and IETF Trust may not be used to endorse MiniBer.

This summary is not legal advice.
