# OBDLink EX on Windows

[Establish the OBDLink EX connection requirements on Windows](https://github.com/seethesaenz/CANary/issues/2) · Documentation review, 17 December 2026 · No hardware tested

Keep **port open**, **EX identified** and **vehicle responding** separate. Only a valid reply to an allowed read establishes the last state. The sequence below is a CANary recommendation based on the OBDLink Family Reference and Programming Manual (FRPM), revision F.

## Open the Windows port

1. Connect USB first. Yellow indicates driver setup succeeded. For red or an unrecognized adapter, check the [EX driver guide](https://support.obdlink.com/support/solutions/articles/43000795654-resolve-obdlink-ex-adapter-driver-issues). Use the FTDI virtual COM port driver for Intel/AMD or install the ARM64 driver manually on Snapdragon/ARM64.
2. Connect the vehicle plug and follow the [EX Windows quick start](https://www.obdlink.com/windows_qsg_ex/) for ignition on, engine off. Expect green. If yellow persists, check connector power and fuses.
3. [Discover available ports](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/guid-devinterface-comport) and open only the selected EX candidate. Close other scan apps because [Windows requires exclusive access](https://learn.microsoft.com/en-us/windows/win32/devio/communications-resource-handles). Start at **115200 baud, 8N1**. Another app may have saved a different rate. [FRPM pp. 8, 30][p8] · [STWBR][p30]

## Identify and configure the adapter

- Send one ASCII command terminated by `0x0D` at a time. Accept echo and optional line feeds. Collect all lines through the ready prompt `>` before continuing. Never probe with a bare carriage return because it repeats the previous command. [FRPM pp. 8–9][p8]
- Check `STDI` for OBDLink EX and hardware revision, then `STI` for chip and firmware. Expect [STN2230, STN2231 or STN2232][p6]. An ELM327 banner alone is insufficient. Stop on an identity mismatch. [Hardware ID][p30] · [Firmware ID][p32] · [EX firmware variants](https://www.scantool.net/scantool/downloads/firmware-updates/)
- Once identified, use [`ATWS`][p19] to restart while retaining the current baud rate. Wait for the new prompt. Set [`ATE0` and `ATL0`][p9] to suppress echo and line feeds. Use [`ATH1` and `ATCAF1`][p13] for CAN to retain responder IDs and let the EX format requests. Expect framing bytes in replies. Require successful settings before proceeding.

## Choose the protocol before sending a vehicle request

**Standard OBD-II.** [`ATSP0`][p19] selects automatic detection. The first data request triggers the search. This setting can affect adapter memory. [`ATM0`][p17] disables remembering the detected protocol. Do not assume this makes every preset change temporary. Avoid `ATSP00`, which erases a saved selection.

**Vehicle traffic starts here.** For a standard read use [`01 00`](https://www.scantool.net/scantool/downloads/103/elm327dsh.pdf#page=29) to request supported PIDs. Validate each decoded `41 00` payload and four bitmap bytes. Inspect [`STPR` or `STPRS`][p35] after detection. Allowlist the operation itself because [`STPX`][p36] can also transmit vehicle data.

**Ford networks.** The [EX specification](https://www.obdlink.com/products/obdlink-ex/) describes electronic switching. The [FRPM preset table][p34] specifies one active CAN channel. Serialize requests, finish the previous reply, close with [`STPC`][p35], select the documented target and verify with `STPR`. Selection alone leaves the channel closed until `STPO` or a request. Treat `?` as a failed selection.

| ISO 15765 network | Connector pins | Rate | 11-bit transmit ID | 29-bit transmit ID |
|---|---|---|---|---|
| HS-CAN | 6 and 14 | 500 kbit/s | `STP33` | `STP34` |
| Ford MS-CAN | typically 3 and 11 | 125 kbit/s | `STP53` | `STP54` |

These [presets][p34] specify transport only. Require independent evidence for the vehicle, module address and enhanced read before sending anything on that network. Restore and verify the prior protocol and addressing before resuming standard reads.

## Timing and recovery

- Keep [normal adaptive timing][p12] for subsequent frames. [`STPTO`][p35] defaults to 102 ms for the first response and zero means infinite. Give the host its own finite deadline covering discovery and all responders.
- [`NO DATA`][p54] can mean filtering, timeout or unsupported data. Never report zero faults from it. For `UNABLE TO CONNECT`, check ignition and power. For `STOPPED`, discard interrupted data. On lost prompt or disconnect, stop polling, reopen and repeat identification and setup. On [wake][p68], wait for the restart prompt.
- For [`CAN ERROR`][p53], check network, rate and wiring. [OBDLink’s 24 November notice](https://www.obdlink.com/support/ex/obdlink-ex-can-error-7-2-1/) flags some revision 2.7.1 units made after June 2026 with serial above 223230440700 and USB voltage above 5.10 V. The notice describes a limited firmware trial. Refer repeated failures to support.
- Leave factory resets and firmware updates to the operator. The [vendor recovery utility](https://support.obdlink.com/support/solutions/articles/43000733076-troubleshoot-obdlink-issues-after-using-other-obd-apps) resets all detected EX and SX units.

## Bench checks before claiming support

- Verify port discovery, actual baud, initial prompt delivery and identifiers on each available EX revision. Test cold start, busy port, sleep and USB reconnection.
- Measure discovery and multi-responder latency separately. Confirm timeout, fragmented reply and cancellation paths cannot replay a request or misattribute late bytes.
- With an instrumented simulator, verify selected bus, headers, filters and traffic across HS → MS → HS. Check saved protocol state after power cycling. Confirm only approved reads and their required protocol traffic reach the bus.

[p6]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=6
[p8]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=8
[p9]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=9
[p12]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=12
[p13]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=13
[p17]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=17
[p19]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=19
[p30]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=30
[p32]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=32
[p34]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=34
[p35]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=35
[p36]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=36
[p53]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=53
[p54]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=54
[p68]: https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf#page=68
