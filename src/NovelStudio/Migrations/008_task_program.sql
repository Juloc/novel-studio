-- Which connected program holds a task (docs/PROGRAM.md): what a program speaks now is told to it and shown on the page of the speaking program. A task that was given out before stays without one.
alter table worker_tasks add column app_id uuid references connected_apps (id) on delete set null;
create index worker_tasks_app_idx on worker_tasks (app_id) where app_id is not null;
