/**
 * Suggestions for the device wizard: common manufacturers, product families and engineering software.
 * It is a convenience list built from the manufacturers' public product pages, not an exhaustive catalog: every field of the
 * wizard also accepts free text, and nothing here is fetched at runtime. Firmware versions are not listed on purpose: they are
 * published per exact catalog number and change often, so they are typed in (or copied from the device).
 * Product names belong to their owners and appear only to name what a device is; no logos or other brand assets are used.
 */
export type DevType = 'plc' | 'hmi' | 'drive' | 'instrument' | 'managed_switch' | 'other';

export interface Software { name: string; versions?: string[] }
export interface Maker { name: string; models: Partial<Record<DevType, string[]>>; software: Partial<Record<DevType, Software[]>> }

const range = (prefix: string, from: number, to: number) => Array.from({ length: to - from + 1 }, (_, i) => `${prefix}${from + i}`);

export const makers: Maker[] = [
  {
    name: 'Rockwell Automation (Allen-Bradley)',
    models: {
      plc: ['ControlLogix 5580', 'ControlLogix 5570', 'GuardLogix 5580', 'CompactLogix 5380', 'CompactLogix 5370', 'Compact GuardLogix 5380', 'Micro850', 'Micro820', 'Micro870', 'MicroLogix 1400', 'MicroLogix 1100', 'SLC 500', 'PLC-5'],
      hmi: ['PanelView Plus 7', 'PanelView Plus 6', 'PanelView 800', 'PanelView 5510'],
      drive: ['PowerFlex 525', 'PowerFlex 523', 'PowerFlex 755', 'PowerFlex 753', 'PowerFlex 4M', 'Kinetix 5500', 'Kinetix 5700'],
      managed_switch: ['Stratix 5700', 'Stratix 5400', 'Stratix 5410', 'Stratix 5800'],
    },
    software: {
      plc: [{ name: 'Studio 5000 Logix Designer', versions: range('v', 32, 38) }, { name: 'Connected Components Workbench' }, { name: 'RSLogix 500' }],
      hmi: [{ name: 'FactoryTalk View Studio (ME)' }, { name: 'Connected Components Workbench' }],
      drive: [{ name: 'Connected Components Workbench' }, { name: 'Studio 5000 Logix Designer', versions: range('v', 32, 38) }],
    },
  },
  {
    name: 'Siemens',
    models: {
      plc: ['SIMATIC S7-1500', 'SIMATIC S7-1200', 'SIMATIC S7-1200 G2', 'SIMATIC S7-300', 'SIMATIC S7-400', 'LOGO!', 'ET 200SP CPU'],
      hmi: ['SIMATIC Basic Panel (KTP)', 'SIMATIC Comfort Panel (TP)', 'SIMATIC Unified Comfort Panel', 'SIMATIC Mobile Panel'],
      drive: ['SINAMICS G120', 'SINAMICS G120C', 'SINAMICS V20', 'SINAMICS S120', 'SINAMICS S210'],
      managed_switch: ['SCALANCE XB-200', 'SCALANCE XC-200', 'SCALANCE XR-300', 'SCALANCE XM-400'],
    },
    software: {
      plc: [{ name: 'TIA Portal', versions: ['V14', 'V15', 'V15.1', 'V16', 'V17', 'V18', 'V19', 'V20', 'V21'] }, { name: 'STEP 7 (classic)', versions: ['V5.5', 'V5.6', 'V5.7'] }],
      hmi: [{ name: 'TIA Portal (WinCC)', versions: ['V14', 'V15', 'V15.1', 'V16', 'V17', 'V18', 'V19', 'V20', 'V21'] }],
      drive: [{ name: 'TIA Portal (Startdrive)', versions: ['V15', 'V16', 'V17', 'V18', 'V19', 'V20', 'V21'] }, { name: 'SINAMICS V-ASSISTANT' }],
    },
  },
  {
    name: 'Schneider Electric',
    models: {
      plc: ['Modicon M580', 'Modicon M340', 'Modicon M262', 'Modicon M251', 'Modicon M241', 'Modicon M221', 'Modicon M258', 'Modicon Quantum', 'Modicon Premium'],
      hmi: ['Magelis HMIGTO', 'Magelis HMIST6', 'Magelis HMISTO', 'Magelis iPC'],
      drive: ['Altivar ATV320', 'Altivar ATV340', 'Altivar Process ATV630', 'Altivar Process ATV930', 'Altivar ATV12', 'Lexium 32'],
    },
    software: {
      plc: [{ name: 'EcoStruxure Machine Expert' }, { name: 'EcoStruxure Control Expert (Unity Pro)' }],
      hmi: [{ name: 'EcoStruxure Operator Terminal Expert (Vijeo Designer)' }],
      drive: [{ name: 'EcoStruxure Machine Expert' }, { name: 'SoMove' }],
    },
  },
  {
    name: 'Omron',
    models: {
      plc: ['NX102', 'NX1P2', 'NX502', 'NJ501', 'NJ301', 'CJ2M', 'CJ2H', 'CP1E', 'CP1L', 'CP1H', 'CS1'],
      hmi: ['NA5', 'NB', 'NS'],
      drive: ['MX2', 'RX', 'J1000', 'V1000', 'G5'],
    },
    software: {
      plc: [{ name: 'Sysmac Studio' }, { name: 'CX-One (CX-Programmer)' }],
      hmi: [{ name: 'Sysmac Studio' }, { name: 'CX-Designer' }],
      drive: [{ name: 'CX-Drive' }],
    },
  },
  {
    name: 'Mitsubishi Electric',
    models: {
      plc: ['MELSEC iQ-R', 'MELSEC iQ-F (FX5U)', 'MELSEC iQ-F (FX5UC)', 'MELSEC FX3U', 'MELSEC L', 'MELSEC Q'],
      hmi: ['GOT2000', 'GOT3000', 'GOT1000'],
      drive: ['FR-A800', 'FR-E800', 'FR-D700', 'MR-J4', 'MR-J5'],
    },
    software: {
      plc: [{ name: 'GX Works3' }, { name: 'GX Works2' }],
      hmi: [{ name: 'GT Designer3' }],
      drive: [{ name: 'FR Configurator2' }, { name: 'MR Configurator2' }],
    },
  },
  {
    name: 'Beckhoff',
    models: { plc: ['CX5200', 'CX5100', 'CX7000', 'CX9020', 'C6015', 'C6030'], hmi: ['CP2xxx', 'CP3xxx'], drive: ['AX5000', 'AX8000'] },
    software: { plc: [{ name: 'TwinCAT 3' }, { name: 'TwinCAT 2' }], hmi: [{ name: 'TwinCAT 3' }], drive: [{ name: 'TwinCAT 3' }] },
  },
  {
    name: 'ABB',
    models: { plc: ['AC500', 'AC500-eCo'], hmi: ['CP600'], drive: ['ACS580', 'ACS880', 'ACS355', 'ACS150', 'ACS310'] },
    software: { plc: [{ name: 'Automation Builder' }], hmi: [{ name: 'Panel Builder 600' }], drive: [{ name: 'Drive Composer' }] },
  },
  {
    name: 'Delta Electronics',
    models: { plc: ['DVP', 'AH500', 'AS series'], hmi: ['DOP-100', 'DOP-B'], drive: ['VFD-E', 'C2000', 'MS300', 'CP2000'] },
    software: { plc: [{ name: 'ISPSoft' }, { name: 'DIAStudio' }], hmi: [{ name: 'DOPSoft' }], drive: [{ name: 'VFDSoft' }] },
  },
  {
    name: 'Phoenix Contact',
    models: { plc: ['PLCnext AXC F 2152', 'PLCnext AXC F 3152', 'ILC 1x1', 'ILC 1x0'], hmi: ['BTP', 'VL2'], managed_switch: ['FL SWITCH 2000', 'FL SWITCH 3000'] },
    software: { plc: [{ name: 'PLCnext Engineer' }, { name: 'PC WORX' }] },
  },
  {
    name: 'WAGO',
    models: { plc: ['PFC100', 'PFC200', 'PFC200 Advanced'], hmi: ['TP 600'], managed_switch: ['Managed Switch 852'] },
    software: { plc: [{ name: 'e!COCKPIT' }, { name: 'CODESYS' }] },
  },
  { name: 'Danfoss', models: { drive: ['VLT AutomationDrive FC 302', 'VLT HVAC Drive FC 102', 'VLT Micro Drive FC 51'] }, software: { drive: [{ name: 'MCT 10 Set-up Software' }] } },
  { name: 'Eaton', models: { plc: ['easyE4', 'XC152', 'XC300'], hmi: ['XV'], drive: ['PowerXL DG1', 'PowerXL DC1', 'SVX9000'] }, software: { plc: [{ name: 'Eaton Automation Tool (xSoft)' }] } },
  { name: 'Endress+Hauser', models: { instrument: ['Promag', 'Promass', 'Cerabar', 'Levelflex'] }, software: { instrument: [{ name: 'PACTware' }, { name: 'FieldCare' }] } },
  { name: 'Emerson', models: { instrument: ['Rosemount 3051', 'Rosemount 3144P'] }, software: { instrument: [{ name: 'AMS Device Manager' }, { name: 'PACTware' }, { name: 'HART configurator' }] } },
  { name: 'Cisco', models: { managed_switch: ['Catalyst IE3300', 'Catalyst IE3400', 'Catalyst IE4000', 'Catalyst IE9300'] }, software: {} },
  { name: 'Hirschmann (Belden)', models: { managed_switch: ['RSP', 'RSPE', 'GRS', 'MACH', 'BOBCAT'] }, software: {} },
  { name: 'Moxa', models: { managed_switch: ['EDS-G500E', 'EDS-4000', 'EDS-500E', 'IKS-G6824A', 'RKS-G4028'] }, software: {} },
];

const norm = (s: string) => s.trim().toLowerCase();
export const findMaker = (name: string) => makers.find((m) => norm(m.name) === norm(name));

/** Manufacturers offering something for this device type (all of them for "other"). */
export const makersFor = (type: string) => makers.filter((m) => type === 'other' || (m.models[type as DevType]?.length ?? 0) > 0).map((m) => m.name);
export const modelsFor = (maker: string, type: string): string[] => {
  const m = findMaker(maker);
  if (!m) return [];
  if (type === 'other') return Object.values(m.models).flat();
  return m.models[type as DevType] ?? [];
};
export const softwareFor = (maker: string, type: string): Software[] => {
  const m = findMaker(maker);
  if (!m) return [];
  if (type === 'other') return Object.values(m.software).flat();
  return m.software[type as DevType] ?? [];
};

export const isIPv4 = (s: string) => /^(\d{1,3})(\.\d{1,3}){3}$/.test(s) && s.split('.').every((n) => Number(n) <= 255);
const toInt = (s: string) => s.split('.').reduce((a, n) => a * 256 + Number(n), 0);
export const isMask = (s: string) => {
  if (!isIPv4(s)) return false;
  const b = toInt(s).toString(2).padStart(32, '0');
  return /^1*0*$/.test(b) && b !== '0'.repeat(32);
};
/** True when the gateway is on the same subnet as the address. */
export const sameSubnet = (ip: string, mask: string, gw: string) => (toInt(ip) & toInt(mask)) === (toInt(gw) & toInt(mask));
