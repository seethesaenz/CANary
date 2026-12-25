# Ford identification and module coverage

This is an identification preview for the reference 2015 F-150 4WD 2.7L. The Ford simulator uses invented identifiers and synthetic ISO-TP frames. No production module definition is bundled. The user's earlier standard scan and idle CSV contain no enhanced replies.

## How discovery works

Physical software ID requests require the experimental checkbox on a manual USB scan. The standard VIN check and explorer are available without opting in.

1. Finish the standard scan. Decode a single consistent Ford VIN locally using its check digit, truck manufacturer, model year, series, drive and engine fields. The VIN does not establish trim, options or module compatibility. See [Ford's 2015 guide](https://content.fordpro.com/content/dam/fordpro/us/en-us/pdf/fleet-vehicles/vin-lookup-and-guides/2015-vin-guide.pdf), [NHTSA's 2015 Ford records](https://static.nhtsa.gov/odi/inv/2016/INRD-RQ16001-66070P.pdf#page=4) and [49 CFR 565.15](https://www.law.cornell.edu/cfr/text/49/565.15).
2. Require a standard 7E8 response and a verified 11-bit 500 kbit/s protocol. STPR `33` identifies the ST preset. For the observed `A6 [AT]` form, independently read ATDPN and require exactly `A6` (automatic selection of AT protocol 6). Repeat the same check after restoring addressing. Other forms skip discovery. See the [OBDLink FRPM, sections 7 and 8.6](https://www.scantool.net/scantool/downloads/682/obdlink_frpm_f.pdf) and [ELM327 protocol table](https://elmelectronics.com/wp-content/uploads/2020/05/ELM327DSL.pdf#page=38). Stay on the active 11-bit 500 kbit/s CAN connection. Use fixed physical transmit, receive and flow-control addresses. See [OBDLink Family Reference and Programming Manual](https://www.scantool.net/downloads/98/stn1100-frpm.pdf) for STPR, ATSH, ATCRA and ATFC commands.
3. Read only [UDS software number F188](https://mk4-wiki.denkdose.de/artikel/can-bus/protokolle/uds/sid_22). Require a correctly assembled reply from the matching address echoing 62 F1 88. Show printable identifiers literally. Preserve unfamiliar binary data as hex. A negative response can prove that the request is unsupported. Silence cannot. With a lost prompt the scan stops. A new connection resets the EX before any further vehicle queries.
4. Restore standard filters, header and automatic flow control before finishing an uninterrupted scan.

## Limits of the address plan

These are candidate address labels. A response does not verify a calibration, wheel position, transmission type or fault decoder. The [2011–2018 address reference](https://www.pickuptrucks.de/media/kunena/attachments/5776/FORScan2011-2018.pdf#page=10) and [2015 F-150 coverage examples](https://github.com/OBDb/Ford-F-150/blob/36a809134b3cda0f31e2067c24e24151a9d5849e/tests/test_cases/2015/command_support.yaml) provide cross-checks. The truck's actual configuration still needs an independent reference scan.

| System | Request → reply | Condition |
| --- | --- | --- |
| Engine | 7E0 → 7E8 | Required standard responder |
| Transmission candidate | 7E1 → 7E9 | Only when 7E9 responded during the standard scan |
| Body | 726 → 72E | Expected |
| Parking aid | 736 → 73E | Optional |
| Infotainment | 7D0 → 7D8 | Optional |

No address sweep, network switching, diagnostic session change, fault clearing, programming or actuator command is used. Secondary network routing, ABS, restraints, steering, cluster, HVAC and four-wheel drive modules remain outside this plan. Additional standard responders appear under their own addresses.

## Verification before adding enhanced definitions

Use a parked truck, a separate reference scan and private sessions. Check each address, software number and network. Keep the original raw exchanges private. Compare transmission fluid temperature twice at distinct temperatures, validate all tire positions, scaling and freshness, and compare populated Ford fault records including subcode and status. Only add interpretations with applicable module versions, documented provenance, redistribution rights and redacted replay tests. See [issue 7](https://github.com/seethesaenz/CANary/issues/7) and [acceptance checks](https://github.com/seethesaenz/CANary/issues/11).
