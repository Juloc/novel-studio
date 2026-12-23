# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

**2026-12-22, a picture script took over the browser of another chat.** It used a fixed port for the headless browser that was already taken, so it steered the other one for some minutes. Now: let the browser choose its port (`--remote-debugging-port=0`, own profile folder) and connect only to the one the script started itself.

**2026-12-22, the speaking program used up the main memory of the PC.** It looked at the free memory only before the first load and not at what the load needs. Now: it knows what each model needs, keeps a reserve and waits or lets go before the reserve is touched.
