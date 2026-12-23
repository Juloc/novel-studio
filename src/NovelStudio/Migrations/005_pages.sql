-- The pages of the studio replace the example list of the start app (docs/PIPELINE.md): its table goes.
drop table if exists sk_items cascade;

-- when the worker last asked (at most once a minute), and which end of a chapter the person was told of ('done' or 'failed'), so the bell rings once
alter table worker_keys add column seen_at timestamptz;
alter table chapters add column told text;
