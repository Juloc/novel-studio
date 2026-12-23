-- A chapter a person moved to the front from the speaking program (docs/PIPELINE.md "The worker"): the higher number is spoken first, before every other rule of the order.
-- Null: in its normal place. Cleared once the chapter is done.
alter table chapters add column front int;
