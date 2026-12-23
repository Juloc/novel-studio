-- The figures of a chapter are shown and can be corrected, and a chapter with new figures may wait for the person (docs/PIPELINE.md "2a. Check the figures").
-- by_hand: a person added the figure, the page says so in place of a role. may_wait is false for every chapter that was here before this script (an update never makes a chapter wait), true for new ones. figures_listed: the figures step wrote chapter_figures (older chapters have no card).
alter table figures add column by_hand boolean not null default false;
alter table chapters add column may_wait boolean not null default false,
  add column figures_listed boolean not null default false;
alter table chapters alter column may_wait set default true;

-- the figures of a chapter: fresh when the figures step found it new here; mentions is how often the text names it, counted once by code
create table chapter_figures (
  chapter_id uuid not null references chapters (id) on delete cascade,
  figure_id  uuid not null references figures (id) on delete cascade,
  fresh      boolean not null default false,
  mentions   int not null default 0,
  primary key (chapter_id, figure_id)
);
create index chapter_figures_figure_idx on chapter_figures (figure_id);

-- names of figures a person said are none: the AI does not bring them back into this story
create table removed_names (
  story_id uuid not null references stories (id) on delete cascade,
  name     text not null,
  primary key (story_id, name)
);
