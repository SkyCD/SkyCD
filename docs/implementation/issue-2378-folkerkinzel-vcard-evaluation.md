# Issue #2378: FolkerKinzel.VCards evaluation for the Loans plugin

## Verdict

Retain `vCardLib.dll` 6.3.2 and the `VCardCodec` normalization layer. The Loans
plugin keeps its current dependency, `BorrowerDocument` and the persisted
contact shape.

`FolkerKinzel.VCards` 8.2.0 passes the repository license gate and handles most
legacy input, but it does not meaningfully reduce the compatibility code. Three
of the current codec responsibilities would still have to stay, and adoption
would add new mapping work:

- Unterminated cards still have to be split out before parsing, because the
  library merges the properties of the following card into the truncated one.
- Quoted-printable soft breaks with space or tab indentation still need the
  existing unfolder; the library drops the continuation text and produces a
  replacement character.
- The persisted `BorrowerVCardAddress.Type` values are `vCardLib`'s
  `AddressType` numbers (for example `Work = 32`), while the candidate stores
  the same information in `ParameterSection.PropertyClass`. A conversion table
  is needed in both directions to preserve the persisted document.
- Stable export needs explicit `VcfOpts.WriteImppExtension`; `VcfOpts.None`
  omits `IMPP` and loses the messenger value, while `VcfOpts.Default` adds a
  `REV` timestamp and a duplicate `X-JABBER` line.

Adoption would replace a one-package parser with a five-package chain without
removing a normalization responsibility, so this evaluation does not switch.

## Method

- The existing Loans suite was run on this branch:
  `dotnet test tests/SkyCD.Plugin.Feature.Loans.Tests/... --configuration Release`
  reports 55 passed, 0 failed.
- A throwaway .NET 10 console probe referenced `FolkerKinzel.VCards` 8.2.0 and
  parsed the checked-in fixtures, every inline card from
  `ContactVCardLegacyFixtureTests`, `ContactVCardTests` and
  `ContactVCardStructuredRoundTripTests`, plus the malformed edge cases below.
  The probe is not committed, matching the #916 evaluation.
- Package metadata was checked on 2026-12-04 against the NuGet flat-container
  index and the package nuspecs. 8.2.0 is the latest stable release; no 8.2.1+
  exists yet.

## Licensing

All resolved packages declare MIT through the nuspec `license` expression, so
the Trivy gate in [dependency-policy.md](../legal/dependency-policy.md) passes.

| Package | Version | License | Dependency of |
|---|---|---|---|
| `FolkerKinzel.VCards` | 8.2.0 | MIT | direct |
| `FolkerKinzel.DataUrls` | 2.0.7 | MIT | `FolkerKinzel.VCards` |
| `FolkerKinzel.MimeTypes` | 5.6.0 | MIT | `FolkerKinzel.DataUrls` |
| `FolkerKinzel.Strings` | 9.5.0 | MIT | `FolkerKinzel.MimeTypes` |
| `FolkerKinzel.Helpers` | 1.1.2 | MIT | `FolkerKinzel.Strings` |

The retained `vCardLib.dll` 6.3.2 is MIT and its declared dependencies resolve
from the .NET 10 shared framework, as recorded in
[issue-916-vcard-codec-evaluation.md](issue-916-vcard-codec-evaluation.md).

## Behaviour matrix

Required behaviour comes from the existing fixtures and tests. The candidate
column is the raw library output through the same field mapping, without the
current normalization layer.

| Behaviour | Current codec (vCardLib 6.3.2) | FolkerKinzel 8.2.0 |
|---|---|---|
| vCard 2.1 / 3.0 / 4.0 properties | Yes | Yes |
| Quoted-printable UTF-8, ISO-8859-1 and Windows-1252 with declared charset | Yes | Yes |
| Quoted-printable soft break without indentation, CRLF and LF input | Yes | Yes |
| Quoted-printable soft break with a space- or tab-indented continuation | Yes | No — decodes `Caf` plus a replacement character; 2 of the 3 `Parse_QuotedPrintableSoftBreakDecodesUtf8AcrossContinuation` cases fail |
| Folded line continuation (leading space) removed during unfolding | Yes | No — the fixture URL becomes `https://example.com/contacts/ jose` (extra space) |
| Grouped properties (`item1.TEL`, `item1.EMAIL`) | Yes | Yes |
| Card without `VERSION` | Yes — injects `VERSION:3.0` | Yes — defaults to 2.1 |
| Truncated card followed by a valid card | Drops the unterminated card | Merges the following card into it: display name `Truncated Person \| Recovered Person`, phone `+1 555 0111` and a `BEGIN=VCARD` non-standard property all land on the truncated card |
| Multiple `TEL`, `EMAIL` and `ADR` values | Yes | Yes |
| Quoted parameters containing `:` or `;` | Yes | Yes |
| `ADR;TYPE=WORK` persisted as `BorrowerVCardAddress.Type = 32` | Yes | No — parsed as `PropertyClass = Work` with `AddressType = null`; needs a conversion table |
| `TEL;VALUE=uri;...;ext=109` normalized to `+1-202-555-0100 ext. 109` | Yes | No — keeps the raw `tel:...;ext=109` value; the existing transform stays |
| Messenger `IMPP` written on export | Yes | Only with `VcfOpts.WriteImppExtension`; `None` drops it, `Default` adds `REV` and `X-JABBER` |
| Export matches the checked-in assertions | Yes | No — emits `FN` before `N`, uppercase types (`TEL;TYPE=VOICE`, `ADR;TYPE=WORK`) and a different property order |

Parser-level checks that the library does improve on: grouped properties and
missing `VERSION` are handled natively, so those parts of `VCardCodec` would
move into the library. That is roughly thirty lines of the current layer, while
the other responsibilities above stay and the mapping grows.

## Why the codec is retained

- **No net reduction.** The compatibility layer keeps card splitting, unfolding
  for indented quoted-printable continuations and folded values, the `TEL` URI
  extension transform, the address-type conversion and the serializer option
  selection. What the library absorbs — property parsing, grouped prefixes and
  a default `VERSION` — is already delegated to `vCardLib`, which accepts the
  same fixtures.
- **New mapping surface.** `FolkerKinzel.VCards` exposes a property-object model
  (`NameProperty`, `AddressProperty`, `OrgProperty`, `TextProperty` with a
  `ParameterSection`, plus `NameBuilder`/`AddressBuilder`). Mapping it to
  `BorrowerDocument` and back is at least the size of the current `Map`/`ToCard`
  pair, and it additionally needs the `PropertyClass`/`AddressType` bridge.
- **Data-integrity regression.** The truncated-card merge corrupts a following
  valid contact; `vCardLib` rejects the card and the current splitter drops it.
- **Five packages instead of one.** `vCardLib.dll` pulls two framework-provided
  dependencies; the candidate pulls four additional packages for a narrow string
  mapping.
- **More export churn.** Uppercase types, `FN`/`N` ordering and the
  `IMPP`/`X-JABBER` handling would change user-visible exports beyond what the
  existing round-trip assertions allow.

## Recorded gaps

If the package is revisited, these are the blocking gaps against the current
import contract:

1. Truncated card absorbs the following card's properties instead of being
   dropped.
2. Quoted-printable soft break with a space- or tab-indented continuation loses
   the continuation text.
3. Folded line continuation retains the fold whitespace, adding a space to the
   URL fixture.
4. `ADR` `TYPE` values moved from `AddressType` to `PropertyClass`, so the
   persisted `BorrowerVCardAddress.Type` integers need a bidirectional mapping.
5. `TEL` URI extensions are not normalized to the `ext. N` text the dialog
   shows.
6. Default serialization either drops `IMPP` or adds `REV` and `X-JABBER`,
   changing the stable export shape.

## Outcome

No source, project, package or persisted-shape changes are made by this issue.
The current implementation and its 55 passing tests remain the contract, and
this document records the evaluation and the gaps.
