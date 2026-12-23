# Changes from 2.0.5 to 3.0.0

| Priority | Original defect | Change |
|---|---|---|
| Critical | Media upload attempted to deserialize an object response as a string. A message could be delivered while the application received null. | One typed response pipeline for text and all media. |
| High | A new unpooled HttpClient was created for each text message. | All operations obtain clients from the same named IHttpClientFactory registration. Handlers are pooled. |
| High | GET error logging wrote the full Telegram URL, including bot token. | Library logging contains only method, status and error type/code; use dedicated DI registration to remove default HTTP loggers. |
| High | Remote/local file contents were fully buffered as byte arrays. | Telegram retrieves public URLs directly; local files are streamed using FileStream + StreamContent. |
| High | HTTP failure envelopes were discarded on multiple paths; retry_after was unavailable. | Consistent typed responses with API errors and response parameters. |
| High | Reflection-based JSON serialization was unsuitable for Native AOT. | JsonSerializerContext and typed serialization; no reflection fallback in the client. |
| Medium | Responses/content were not always disposed and the factory client was held for the object's lifetime. | Deterministic disposal of requests, responses, content and factory clients. |
| Medium | getUpdates could not use long polling or cancellation. | Long-polling and CancellationToken overloads. |
| Medium | Media filenames were parsed including URL queries; file_type was ignored. | Infer from URI path; validate explicit file_type; support document and file_id. |
| Medium | Media ignored reply_to_msg_id; keyboard Text was not always mapped to text; null button fields were serialized. | Shared reply_parameters and source-generated keyboard serialization with absent null fields. |
| Medium | SendMessageAsync modified the caller's SendM. | No mutation; default HTML in DTO and explicit plain text. |
| Medium | Large inbound file_size could overflow Int32; update DTO omitted common events. | Int64 file_size; new_chat_members, document, edited/channel messages and callback queries. |
| Medium | README advanced the offset only for updates with a message. | Polling example advances after processing or intentionally ignoring any update. |

Legacy public method overloads are preserved. Behavioral changes and integration requirements are described in README.md.

Validation: static review and archive integrity checks only in the supplied workspace; no .NET SDK or live Telegram test was available. Fifteen offline regression cases are included for local execution.
