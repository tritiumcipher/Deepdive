# Skydive capability mapping

This application is an offline Windows agent. It follows Skydive's interaction model, with local constraints.

## Continuous observation
While a task is running, the session observer samples the active window and accessible controls on a short interval and keeps only the latest in-memory observation. This is sampled live observation on CPU, not a cloud video model.

## On-screen guidance
The overlay can show status captions, circle controls, and display short labels. `annotate_control` and `clear_annotations` are available to the planner.

## Takeover and safety
- Type a follow-up while a task is running to steer it
- Speak a follow-up when offline voice is enabled and memory allows
- Move the mouse to take over and pause
- Press Esc twice within one second to stop
- Sensitive actions such as delete and send pause for review

## Privacy
Screen and audio captures stay on this computer. Temporary screenshots and WAV files are deleted after use unless retention is explicitly enabled. Nothing is uploaded or used for training.
