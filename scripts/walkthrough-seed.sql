-- Rows for the walkthrough (tools/walkthrough.sh): run once in its throwaway database, after the test account exists.
-- Made-up data only (SEC-06). Chapters in every state (running, waiting for the PC, AI off, failed, done with a play, unsure pieces, a long title, a second person).
-- Three more people for the people pages: one active, one blocked, one invited who has no link any more (a link is a secret nobody can write into a file). Made-up names, no password and no key that anybody could use.
insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state) values
  ('00000000-0000-7000-8000-0000000000a1', 'ines', '', '', true, array['member'], 'active'),
  ('00000000-0000-7000-8000-0000000000a2', 'noor', '', '', true, array['viewer'], 'blocked'),
  ('00000000-0000-7000-8000-0000000000a3', 'omar', '', '', false, array['member'], 'invited');

-- Stories of the first person and one of another person (made up). Chapter ids end in the state they show.
insert into stories (id, user_id, title, language)
select '00000000-0000-7000-8000-0000000005a1'::uuid, id, 'Die Brücke am Fluss', 'de' from users order by created_at limit 1;
insert into stories (id, user_id, title, language) values ('00000000-0000-7000-8000-0000000005a2', '00000000-0000-7000-8000-0000000000a1', 'Eine Geschichte einer anderen Person', 'de');

insert into figures (id, story_id, number, name, sex, age, voice, seed) values
  ('00000000-0000-7000-8000-0000000005f0', '00000000-0000-7000-8000-0000000005a1', 0, 'Narrator', 'unknown', 'adult', 'A calm narrator voice.', 1),
  ('00000000-0000-7000-8000-0000000005f1', '00000000-0000-7000-8000-0000000005a1', 1, 'Mira', 'female', 'adult', 'A warm young voice.', null),
  ('00000000-0000-7000-8000-0000000005f2', '00000000-0000-7000-8000-0000000005a1', 2, 'Kael', 'male', 'old', 'A rough old voice.', null);

insert into chapters (id, story_id, number, title, body, state, ai, ai_note, error, figures_done, labelled, created_at) values
  ('00000000-0000-7000-8000-000000005c01', '00000000-0000-7000-8000-0000000005a1', 1, 'Der Leuchtturm', 'Text', 'done', 'done', null, null, true, true, now() - interval '5 days'),
  ('00000000-0000-7000-8000-000000005c02', '00000000-0000-7000-8000-0000000005a1', 2, 'Ein sehr langer Kapiteltitel, der auf dem Handy über mehrere Zeilen gehen muss, weil er so viel erzählt', 'Text', 'done', 'off', 'ai_off', null, true, true, now() - interval '4 days'),
  ('00000000-0000-7000-8000-000000005c03', '00000000-0000-7000-8000-0000000005a1', 3, 'Nebel', 'Text', 'failed', 'done', null, 'lost', true, true, now() - interval '3 days'),
  ('00000000-0000-7000-8000-000000005c04', '00000000-0000-7000-8000-0000000005a1', 4, 'Die Nacht', 'Text', 'voices', 'done', null, null, true, true, now() - interval '2 hours'),
  ('00000000-0000-7000-8000-000000005c05', '00000000-0000-7000-8000-0000000005a1', 5, 'Am Morgen', 'Text', 'speaking', 'done', null, null, true, true, now() - interval '10 minutes'),
  ('00000000-0000-7000-8000-000000005c06', '00000000-0000-7000-8000-0000000005a2', 1, 'Nicht deines', 'Text', 'done', 'done', null, null, true, true, now() - interval '1 day'),
  ('00000000-0000-7000-8000-000000005c07', '00000000-0000-7000-8000-0000000005a1', 6, 'Neue Gesichter', 'Mira sah Kael an. „Wo ist die Laterne?“, fragte Mira.', 'checking', 'done', null, null, true, false, now() - interval '1 minute');

-- the figures of a chapter that waits for the person (one new), and of a finished one
update chapters set figures_listed = true where id in ('00000000-0000-7000-8000-000000005c01', '00000000-0000-7000-8000-000000005c07');
insert into chapter_figures (chapter_id, figure_id, fresh, mentions) values
  ('00000000-0000-7000-8000-000000005c01', '00000000-0000-7000-8000-0000000005f1', false, 1),
  ('00000000-0000-7000-8000-000000005c07', '00000000-0000-7000-8000-0000000005f1', true, 2),
  ('00000000-0000-7000-8000-000000005c07', '00000000-0000-7000-8000-0000000005f2', false, 1);

insert into plays (id, chapter_id, hash, seconds, starts) values
  ('00000000-0000-7000-8000-0000000005b1', '00000000-0000-7000-8000-000000005c01', repeat('a', 64), 14,
   '{"0000000000007000800000000005d101":0,"0000000000007000800000000005d102":2,"0000000000007000800000000005d103":6,"0000000000007000800000000005d104":9}'),
  ('00000000-0000-7000-8000-0000000005b2', '00000000-0000-7000-8000-000000005c02', repeat('b', 64), 752, '{}');
update chapters set play_id = '00000000-0000-7000-8000-0000000005b1' where id = '00000000-0000-7000-8000-000000005c01';
update chapters set play_id = '00000000-0000-7000-8000-0000000005b2' where id = '00000000-0000-7000-8000-000000005c02';

insert into sounds (story_id, hash, seconds, words) values
  ('00000000-0000-7000-8000-0000000005a1', repeat('1', 64), 2, 1), ('00000000-0000-7000-8000-0000000005a1', repeat('2', 64), 2, 0.6);

insert into pieces (id, chapter_id, number, kind, start, length, paragraph, body, figure_id, mood, sure, sound)
select ('00000000-0000-7000-8000-00000005d' || c.d || '0' || p.n)::uuid, c.id::uuid, p.n, p.kind, 0, 1, p.n, p.body, p.figure::uuid, p.mood, p.sure, p.sound
from (values ('1', '00000000-0000-7000-8000-000000005c01'), ('2', '00000000-0000-7000-8000-000000005c02'), ('3', '00000000-0000-7000-8000-000000005c03'),
             ('4', '00000000-0000-7000-8000-000000005c04'), ('5', '00000000-0000-7000-8000-000000005c05')) as c(d, id)
cross join (values
  (1, 'narration', 'Der Morgen war grau, und der Fluss lag still unter der alten Brücke.', '00000000-0000-7000-8000-0000000005f0', 'calm', true, repeat('1', 64)),
  (2, 'speech', 'Komm, jetzt.', '00000000-0000-7000-8000-0000000005f1', 'glad', true, repeat('2', 64)),
  (3, 'thought', 'Ob er wohl kommt?', '00000000-0000-7000-8000-0000000005f1', 'afraid', false, null),
  (4, 'speech', 'Warte!', '00000000-0000-7000-8000-0000000005f2', 'angry', true, null)
) as p(n, kind, body, figure, mood, sure, sound);

-- What this app is connected to (CONTRACT-03, the asking half; the page /settings/connect): the hub (with the sign-in client and the AI connection its connect made) and another app. Made-up names and addresses; no key (the hub's key is the hub's setting).
insert into app_connections (id, origin, kind, name, base_url, key_sealed, scopes, app_id, signin_issuer, ai_base, linked_at) values
  ('00000000-0000-7000-8000-0000000000d1', 'https://hub.example', 'hub', 'hub.example', 'https://hub.example', null, array['ai', 'signin'], 'app-seed-1', 'https://hub.example', 'https://ai.example', now() - interval '2 days'),
  ('00000000-0000-7000-8000-0000000000d2', 'https://notes.example', 'app', 'notes.example', 'https://notes.example', null, array['notes.read'], 'app-seed-2', null, null, now() - interval '5 hours');

-- Four access tokens for the page of the tokens (1.3): a live one with all rights that was used, a live read-only one made by the administrator for another person, one that has ended, one that was taken back. Made-up names; the hashes are filler no token hashes to.
insert into access_tokens (id, user_id, name, hash, read_only, created_at, created_by, expires_at, last_used_at, revoked_at)
select t.id::uuid, coalesce(t.person_id, u.id), t.name, 'seed-filler-hash-not-a-token-' || t.n, t.read_only, now() - interval '20 days', u.id, now() + t.ends, t.used, t.revoked
from (values
  (1, '00000000-0000-7000-8000-0000000000e1', null::uuid, 'Claude on the laptop, with a name long enough to wrap on a phone', false, interval '70 days', now() - interval '3 hours', null::timestamptz),
  (2, '00000000-0000-7000-8000-0000000000e2', '00000000-0000-7000-8000-0000000000a1'::uuid, 'Reading list sync', true, interval '160 days', null::timestamptz, null::timestamptz),
  (3, '00000000-0000-7000-8000-0000000000e3', null::uuid, 'Old script', false, interval '-2 days', now() - interval '12 days', null::timestamptz),
  (4, '00000000-0000-7000-8000-0000000000e4', null::uuid, 'Test token', true, interval '30 days', null::timestamptz, now() - interval '1 day')
) as t(n, id, person_id, name, read_only, ends, used, revoked)
cross join (select id from users order by created_at limit 1) as u;

-- Notifications of the first person (SHELL-05, decision 399): three apps, one read, a warning and a danger one, a link and one without, one long body, so the page, the centre and the sheet are walked with a list in it. Made-up text.
insert into notifications (user_id, app, kind, title, body, link, level, created_at, read_at)
select u.id, t.app, t.kind, t.title, t.body, t.link, t.level, now() - t.ago, t.read_at
from (select id from users order by created_at limit 1) as u, (values
  ('novel-studio', 'novel.ready', 'Your audio play is ready', 'Der Leuchtturm', '/', 'ok', interval '5 minutes', null::timestamptz),
  ('novel-studio', 'backup.late', 'The backup is late', 'It has not run since yesterday evening; a long line so the row has to wrap on a phone and still reads well.', '/settings', 'warn', interval '3 hours', null),
  ('calendar', 'sync.failed', 'The calendar could not be read', 'The address answered with an error.', 'https://calendar.example/status', 'danger', interval '1 day', null),
  ('notes', 'note.shared', 'A note was shared with you', '', null, 'info', interval '2 days', now() - interval '1 day')
) as t(app, kind, title, body, link, level, ago, read_at);
