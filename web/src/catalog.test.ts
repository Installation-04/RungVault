import { describe, expect, it } from 'vitest';
import { isIPv4, isMask, makersFor, modelsFor, sameSubnet, softwareFor } from './catalog';

describe('device catalog', () => {
  it('offers models and software by manufacturer and type, and accepts nothing it does not know', () => {
    expect(makersFor('plc')).toContain('Siemens');
    expect(makersFor('managed_switch')).toContain('Moxa');
    expect(softwareFor('Emerson', 'instrument').map((x) => x.name)).toContain('PACTware');
    expect(makersFor('managed_switch')).not.toContain('Beckhoff');
    expect(modelsFor('Siemens', 'plc')).toContain('SIMATIC S7-1500');
    expect(modelsFor('siemens', 'hmi')).not.toContain('SIMATIC S7-1500');
    expect(modelsFor('Unknown maker', 'plc')).toEqual([]);
    expect(softwareFor('Siemens', 'plc')[0].versions).toContain('V21');
  });
  it('checks addresses, masks and the gateway subnet', () => {
    expect(isIPv4('192.168.1.10')).toBe(true);
    expect(isIPv4('10.0.0.999')).toBe(false);
    expect(isIPv4('1.2.3')).toBe(false);
    expect(isMask('255.255.255.0')).toBe(true);
    expect(isMask('255.0.255.0')).toBe(false);
    expect(isMask('0.0.0.0')).toBe(false);
    expect(sameSubnet('192.168.1.10', '255.255.255.0', '192.168.1.1')).toBe(true);
    expect(sameSubnet('192.168.1.10', '255.255.255.0', '192.168.2.1')).toBe(false);
  });
});
