# 0073 The pages speak the language of the person

Status: accepted
Date: 2027-01-02
Extends: 0057 (issue #84)

## Context

The pages spoke English only. They have about 1800 texts, and the API adds messages of its own. Language is a
choice of the person: several people with different languages work in one installation.

## Decision

- **The English text in the code is the key**, as with gettext: `L.T("Remove {0}", name)`, `L.N(count, "{0} file",
  "{0} files")`. Code stays readable, and a text nobody translated yet appears in English and not as a name.
- **One file per language** in `src/AgentFlowCode.Web/Languages`, built into the program. A file more is a
  language more; the choice in the header and under "Colours and language" finds it by itself.
- **The API speaks English.** Its English sentence is the code of a message: the pages find the pattern again and put
  the values into the sentence of the person's language (`L.Of`). So programs over REST and MCP keep one
  language, and there is no second list of error codes that has to be kept in step.
- There are English, German, Spanish, French, Italian, Portuguese, Turkish, Indonesian, Korean, Chinese and Bengali.
  The other scripts use the fonts of the person's system, so the program does not have to carry them.
- The choice is kept in the cookie of ASP.NET; without one the browser decides, and last English.
- Days, times and numbers follow the language, in English as ISO dates. Values for styles and drawings do not.
- **Not translated:** what people or models wrote, names of products (also our own, the wordmark) and fields, YAML, the log, and the
  instructions to the model, which answers in the language it is spoken to.

## Consequences

- `LanguageTests` fails when a page says something outside `L`, when a language lacks a text or has one nobody says
  any more, and when a translation loses a value. So a change of a text is a change in every language.
- A text that changes in English loses its translations. That is wanted: they may be wrong then.
- Messages that do not come from a controller, such as the reason why an agent failed, stay English.
