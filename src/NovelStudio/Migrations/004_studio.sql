-- From a chapter to an audio play (docs/PIPELINE.md). Every row belongs to a person: stories carry the person, everything else hangs on a story, a chapter, a figure
-- or the person themselves, and is deleted with it (on delete cascade). The files of the sounds lie under BASE_DATA/novel/<story id>/ and are named by their hash.
create table stories (
  id         uuid primary key,
  user_id    uuid not null references users (id) on delete cascade,
  title      text not null,
  language   text not null check (language in ('de', 'en')),
  created_at timestamptz not null default now()
);
create index stories_user_idx on stories (user_id);

-- number 0 is the narrator. voice is an English description; seed is the chosen calm clip (null until one is chosen)
create table figures (
  id         uuid primary key,
  story_id   uuid not null references stories (id) on delete cascade,
  number     int not null,
  name       text not null,
  aliases    text[] not null default '{}',
  sex        text not null default 'unknown',
  age        text not null default 'unknown',
  role       text not null default '',
  voice      text not null,
  seed       int,
  created_at timestamptz not null default now(),
  unique (story_id, number)
);

create table plays (
  id         uuid primary key,
  chapter_id uuid not null,
  hash       text not null,
  seconds    double precision not null,
  starts     jsonb not null,
  created_at timestamptz not null default now()
);

-- state: splitting, figures, labelling, voices, speaking, mixing, done, failed. ai: pending, done, off, stopped
create table chapters (
  id           uuid primary key,
  story_id     uuid not null references stories (id) on delete cascade,
  number       int not null,
  title        text not null,
  body         text not null,
  state        text not null default 'splitting',
  ai           text not null default 'pending',
  ai_note      text,
  order_id     uuid,
  figures_done boolean not null default false,
  labelled     boolean not null default false,
  error        text,
  play_id      uuid references plays (id) on delete set null,
  created_at   timestamptz not null default now(),
  unique (story_id, number)
);
alter table plays add constraint plays_chapter_fk foreign key (chapter_id) references chapters (id) on delete cascade;
create index plays_chapter_idx on plays (chapter_id);

-- start and length are the place in chapters.body; body is what is spoken (without the marks)
create table pieces (
  id           uuid primary key,
  chapter_id   uuid not null references chapters (id) on delete cascade,
  number       int not null,
  kind         text not null check (kind in ('narration', 'speech', 'thought')),
  start        int not null,
  length       int not null,
  paragraph    int not null,
  break_after  boolean not null default false,
  body         text not null,
  figure_id    uuid references figures (id) on delete cascade,
  mood         text not null default 'calm',
  sure         boolean not null default true,
  split_unsure boolean not null default false,
  rule_figure  uuid references figures (id) on delete set null,
  by_person    boolean not null default false,
  ai_done      boolean not null default false,
  looked       boolean not null default false,
  roll         int not null default 0,
  sound        text,
  unique (chapter_id, number)
);

-- a sound is known by the hash of everything that made it; words is the share of words the worker heard right
create table sounds (
  story_id   uuid not null references stories (id) on delete cascade,
  hash       text not null,
  seconds    double precision not null,
  words      double precision not null,
  heard      text not null default '',
  created_at timestamptz not null default now(),
  primary key (story_id, hash)
);
create index sounds_hash_idx on sounds (hash);

create table voice_clips (
  figure_id  uuid not null references figures (id) on delete cascade,
  hash       text not null,
  mood       text not null,
  seed       int not null,
  seconds    double precision not null,
  pitch      double precision not null,
  cut        boolean not null,
  words      double precision not null,
  created_at timestamptz not null default now(),
  primary key (figure_id, hash)
);

-- hashes: what the task makes; a task whose hashes nobody wants any more is deleted. lease is the id the worker holds while it works
create table worker_tasks (
  id          uuid primary key,
  kind        text not null check (kind in ('clip', 'speak', 'mix')),
  story_id    uuid not null references stories (id) on delete cascade,
  chapter_id  uuid not null references chapters (id) on delete cascade,
  hashes      text[] not null,
  input       jsonb not null,
  meta        jsonb not null,
  state       text not null default 'waiting' check (state in ('waiting', 'leased', 'done', 'failed')),
  lease       uuid unique,
  lease_until timestamptz,
  worker      text,
  takes       int not null default 0,
  failures    int not null default 0,
  error       text,
  created_at  timestamptz not null default now()
);
create index worker_tasks_open_idx on worker_tasks (kind, state);
create index worker_tasks_story_idx on worker_tasks (story_id);

create table worker_keys (
  id         uuid primary key,
  hash       bytea not null unique,
  created_by uuid not null references users (id) on delete cascade,
  created_at timestamptz not null default now(),
  revoked_at timestamptz
);
