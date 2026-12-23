-- The setup of the program on the PC in more detail (docs/PROGRAM.md). parts: done and total of libraries, install and models, in that order (six numbers); percent of the whole setup, speed in bytes per second, left in seconds.
-- All of it only counts during the setup, so it is empty in every other phase.
alter table speaking_programs add column parts bigint[] check (parts is null or cardinality(parts) = 6),
  add column percent int, add column speed bigint, add column left_seconds bigint;
