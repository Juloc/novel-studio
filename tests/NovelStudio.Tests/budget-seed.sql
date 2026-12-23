-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06): 200 stories and 10 000 chapters of the person, each with a sentence, so a page that asks in a loop or draws everything is red.
with s as (
  insert into stories (id, user_id, title, language)
  select gen_random_uuid(), $1, 'Story ' || g, 'de' from generate_series(1, 200) g returning id
), c as (
  insert into chapters (id, story_id, number, title, body, state, labelled)
  select gen_random_uuid(), s.id, g, 'Chapter ' || g || ' & more', 'Text', 'done', true from s cross join generate_series(1, 50) g returning id
)
insert into pieces (id, chapter_id, number, kind, start, length, paragraph, body)
select gen_random_uuid(), c.id, 1, 'narration', 0, 4, 1, 'Text' from c;
