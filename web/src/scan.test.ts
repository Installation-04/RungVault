import { expect, it } from 'vitest';
import { deviceOfCode } from './Scan';

it('reads the device id from a label and ignores any other code', () => {
  const id = '0192f3a4-7b1c-7d2e-8a3b-4c5d6e7f8a9b';
  expect(deviceOfCode(`https://vault.example.test/?device=${id}`)).toBe(id);
  expect(deviceOfCode(`http://10.0.0.5:5080/?device=${id}&x=1`)).toBe(id);
  expect(deviceOfCode('https://vault.example.test/?device=not-an-id')).toBeNull();
  expect(deviceOfCode('hello')).toBeNull();
  expect(deviceOfCode('https://vault.example.test/')).toBeNull();
});
