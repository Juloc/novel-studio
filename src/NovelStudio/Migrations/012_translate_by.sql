-- Who translates a chapter in another language, chosen when its translation starts and kept (docs/PIPELINE.md "0. Translate"): 'pc' the program on the person's PC, 'claude' the AI. Null: never translated.
-- What was translated or started before this script was the AI's.
alter table chapters add column translate_by text check (translate_by in ('pc', 'claude'));
update chapters set translate_by = 'claude' where source is not null or source_lines > 0;

-- the program on the PC translates too
alter table worker_tasks drop constraint worker_tasks_kind_check;
alter table worker_tasks add constraint worker_tasks_kind_check check (kind in ('translate', 'clip', 'speak', 'mix'));
