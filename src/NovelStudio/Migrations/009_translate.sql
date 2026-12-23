-- A chapter pasted in another language than its story's is translated first (docs/PIPELINE.md "0. Translate"). source keeps the original once body holds the translation; null: never translated.
-- While it is translated: translated holds the finished lines ({"3": "..."}), so nothing is asked twice; source_lines how many lines there are to translate (0: no translation); the flags which titles
-- came from the text and may be translated too (a title a person typed stays).
alter table chapters add column source text,
  add column translated jsonb not null default '{}',
  add column source_lines int not null default 0,
  add column title_from_text boolean not null default false,
  add column story_from_text boolean not null default false;
