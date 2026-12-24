# Lessons

What went wrong in this app, so it happens once (DOC-06). Three lines each: what happened, why, what prevents it now. Read this and `base/LESSONS.md` before work. Nothing private (SEC-06).

**2026-12-22, a picture script took over the browser of another chat.** It used a fixed port for the headless browser that was already taken, so it steered the other one for some minutes. Now: let the browser choose its port (`--remote-debugging-port=0`, own profile folder) and connect only to the one the script started itself.

**2026-12-22, the speaking program used up the main memory of the PC.** It looked at the free memory only before the first load and not at what the load needs. Now: it knows what each model needs, keeps a reserve and waits or lets go before the reserve is touched.

**2026-12-23, the speaking program could not load a voice without the internet.** A check of the model library asked the hub by itself; the lab was always online, so nobody saw it. Loading from a folder instead would have changed how the text is read, and so the voices, without an error. Now: the check is off (`worker/models.py`), and a new version of the model libraries is tried offline with a real sentence, and its tokens compared with the ones before.

**2026-12-23, the pictures at 150 and 200 % showed a broken window that was not broken.** Avalonia's `RenderTargetBitmap` with another resolution draws what lies in a border with a shadow at the wrong place. Now: the picture run tells the real window that its screen changed (`WM_DPICHANGED`) and takes a picture of what Windows shows.

**2026-12-24, the page of a running chapter loaded itself again every few seconds.** The job panel writes a `<noscript>` refresh; in the answer of the live region it is parsed as a real element and ran when the new panel came in. Now: the base takes no `noscript` over from an answer (dev.89; the app's own stopgap is gone since 0.1.0-dev.11); a live page is watched for some seconds in the browser, not only looked at.

**2026-12-24, a grown man sounded like another person when angry.** The pitch of every clip was measured and stored, and the difference (105 Hz calm, 360 Hz angry) was reported, but the code took the only clip made. Now: a mood clip is chosen by its pitch against the calm clip, and a measurement that matters is a rule in code with a test.
