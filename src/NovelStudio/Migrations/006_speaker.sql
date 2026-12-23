-- The program on the PC connects by base's connect (docs/PROGRAM.md): the key a person copied is gone with its table. What each connected program said last is kept beside its connection and goes with it.
drop table if exists worker_keys;

create table speaking_programs (
  app_id  uuid primary key references connected_apps (id) on delete cascade,
  name    text,
  version text,
  phase   text,
  step    text,
  done    bigint,
  total   bigint,
  code    text,
  seen_at timestamptz not null
);
