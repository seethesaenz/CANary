# Live polling replay

The replay compared the scheduler at `7a558ca` with the recording update on the same scripted adapter. Each request took 60 ms of simulated time. Each selection ran for ten simulated minutes with all requests initially due. One module answered every PID. Worst wait is the longest interval between successive samples of that PID. The [per-channel results](polling-replay.csv) include errors.

| Selection | Channels | Sensor | Previous Hz | Current Hz | Previous worst wait | Current worst wait |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Custom | 2 | RPM | 8.002 | 9.805 | 160 ms | 120 ms |
| Overview | 5 | RPM | 4.502 | 4.167 | 300 ms | 240 ms |
| Comprehensive | 42 | RPM | 1.670 | 4.167 | 840 ms | 240 ms |
| EVAP priorities | 13 | Commanded purge | 4.167 | 6.250 | 300 ms | 180 ms |

High-priority requests can use three successive slots when a lower tier is overdue. Comprehensive consequently spends more time on RPM, speed and throttle. The CSV shows the cost in lower-tier intervals. The EVAP comparison applies the same priority map to both schedulers. Compare rows 2E and 54 under EVAP and Comprehensive for the effect of selecting that preset.

A Windows WPF replay used a 900 × 700 offscreen window, the real LiveChart controls and a scroll viewer. Each iteration updated all charts, requested a render and measured time until the next WPF rendering callback. The table gives the 95th percentile of 30 iterations after six warm-up iterations. It measures dispatcher and chart work before composition. Interactive input-to-display latency still needs a physical check.

| Charts | Previous p95 | Current p95 |
| ---: | ---: | ---: |
| 2 | 18.4 ms | 19.0 ms |
| 5 | 38.5 ms | 23.4 ms |
| 42 | 207.2 ms | 25.0 ms |

A separate recorder replay appended 7,201 samples to SQLite over two simulated hours, finalized the recording, then reopened and verified its duration, sample count and completion state.

Physical sign-off requires a parked EX run, two hours of continuous recording, a measured graph response under 100 ms, and locked and minimized Modern Standby checks on AC and battery. Inspect power request ownership during recording and after stopping with `powercfg /requests`. Check the outage against capture timestamps after forced suspension.
