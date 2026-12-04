# Issue #2419: Keyless Google Translate web endpoint

## Verdict

Adopt the unofficial Google Translate web endpoint as a separate, opt-in translation
provider (`google-web`). The official `google` backend (Google Cloud Translation, API key
required) remains first in the provider list and stays the default, so no existing
configuration changes.

The provider is labeled "Google Translate (unofficial, no key)" in Options → Translations
and its description states that Google does not support it publicly: it has no guaranteed
availability, stability, or published quota and may change or be blocked at any time. The
application does not claim any free usage allowance for it.

## Endpoint

The provider calls the same endpoint that the Google Translate web front end uses:

```
GET https://translate.googleapis.com/translate_a/single
    ?client=gtx&sl=auto&dt=t&tl=<target>&q=<text>
```

The response is a nested array; element `0` is a list of translated sentence chunks whose
first element is the translated text, so the chunks are concatenated into one value. Both
evaluated community implementations use this shape:

- [translatepy `google.py`](https://github.com/Animenosekai/translate/blob/main/translatepy/translators/google.py)
  (`GoogleTranslateV2`, `client=gtx`, `dt=t`, joins `sentence[0]`).
- [translate-tools core `GoogleTranslator/index.ts`](https://github.com/translate-tools/core/blob/master/src/translators/GoogleTranslator/index.ts)
  (`translate_a/single`, joins `chunk[0]`).

There is no official documentation for this endpoint. Google's published terms and the
Cloud Translation API documentation describe the supported, authenticated API, not this
one.

## Library evaluation

No maintained .NET 10 package exposes this keyless endpoint. The official
`Google.Cloud.Translation.V2` client targets the authenticated Cloud Translation API (a
service account or API key), which the existing `google` provider already covers.
Community implementations are Python and TypeScript; there is no .NET port to depend on,
and the referenced TypeScript implementation additionally depends on a token generator for
other endpoints that are not needed here.

A small `HttpClient` implementation is therefore retained, per AGENTS.md rule 10: it adds
no package, no transitive license obligation, and matches the request/response shape above.
It reuses the existing 20-second `HttpClient` timeout and the existing
`TranslationProviderErrorClassifier`.

## Behaviour

| Concern | Behaviour |
|---|---|
| API key | None. The provider is selectable and testable without entering a key. |
| Request size | One value per request; a single value longer than 4,000 characters fails before sending, matching the limit used by the community implementations. |
| Timeout | The shared 20-second client timeout; a timeout surfaces as "the service request timed out". |
| Throttling | Up to 3 attempts for `429 Too Many Requests` and `503 Service Unavailable`, with 400 ms and 800 ms backoff. After the last attempt the error says the endpoint is throttling requests. |
| Endpoint changes | A non-JSON body (for example an HTML block page) or a response without the expected array shape reports that the endpoint returned an unexpected response and may have changed. |
| Other rejections | An unsupported target language is reported as such; other statuses report that the endpoint refused the request and may be blocked or unavailable. |
| Offline / network | `HttpRequestException` reports that the endpoint could not be reached and asks the user to check the network connection. |
| Cancellation | Caller cancellation still propagates as `OperationCanceledException`. |
| Test button | The existing Options → Translations test sends one sample through the keyless provider and maps throttling, network and timeout failures to the existing localized messages. |

The GenDesc translation flow keeps its contract: values are translated in order, one result
per value, and the provider throws `TranslationRequestException` instead of returning
partial output.

## Testing

Integration tests in `tests/SkyCD.Plugin.Feature.GenDesc.Tests` cover:

- the unauthenticated `GET` request shape and multi-segment concatenation;
- one request per value, in input order;
- retry after `429`/`503` and the bounded-throttling error afterwards;
- unexpected response bodies (HTML, JSON object, empty array);
- oversized values rejected before any request;
- unreachable endpoint and timeout/cancellation behaviour;
- the Settings test button sending one keyless sample;
- localized provider and setup text for English and Lithuanian.

## Recorded gaps

- The endpoint is unofficial and may change or be blocked without notice; the provider
  cannot guarantee availability. Users who need a supported service should use the
  official Google Cloud Translation, DeepL, or Microsoft Translator providers.
- No usage limit is claimed for this provider because Google publishes none for the
  unofficial endpoint.
