// SPDX-License-Identifier: AGPL-3.0-or-later
import { defineConfig, devices } from '@playwright/test';
import { BASE, GATE_STATO, rifiutaSeNonProve } from './ambiente';

// Gli E2E girano solo sull'ambiente delle prove (deploy/docker-compose.prove.yml): il cluster di sviluppo non si tocca.
rifiutaSeNonProve();
process.env.AMBIENTE = 'prove';   // i `make` lanciati dai test agiscono sull'ambiente delle prove

export default defineConfig({
  testDir: './tests',
  globalSetup: './global-setup.ts',
  timeout: 60_000,
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: BASE,
    storageState: GATE_STATO,   // il cookie dell'accesso riservato (global-setup); chi prova il gate da anonimo lo toglie
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'computer', use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 800 } } },
    { name: 'telefono', use: { ...devices['Pixel 7'], viewport: { width: 390, height: 844 } } },
  ],
});
