# tinyasr, as Cloudict uses it

A copy of [tinyasr](https://github.com/dkaraush/tinyasr), commit
`39021c53` (2026-12-23), GPL-3.0-or-later, without its models and web demo.

Changed for Cloudict in `src/session.rs` (2026-12-25):

- the last word before a pause is no longer written twice: a sentence closed by a pause leaves out
  the streaming pass's own copy of its last words, as the live text already did (`stream_tail`);
- a word that starts just before the cut after a finished sentence is kept
  ([#30](https://github.com/dkaraush/tinyasr/issues/30));
- upstream pull requests [#33](https://github.com/dkaraush/tinyasr/pull/33) (very short words are
  not dropped) and [#34](https://github.com/dkaraush/tinyasr/pull/34) (silence is not decoded).

`src/lib.rs` leaves its compiler warnings to upstream.

To update: replace this folder with a newer upstream commit and apply what it still lacks.
