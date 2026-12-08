import { ChildProcess, spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import path from 'node:path';

/** Arranca el simulador de Python del esqueleto y devuelve la función que lo detiene al final. */
export default async function globalSetup(): Promise<() => Promise<void>> {
  const simulador = path.resolve(__dirname, '../../simulator');
  const python = [path.join(simulador, '.venv/Scripts/python.exe'), path.join(simulador, '.venv/bin/python')].find(existsSync);
  if (!python) {
    throw new Error('Falta el entorno del simulador: cd simulator && python -m venv .venv && pip install -e ".[dev]"');
  }

  const proceso: ChildProcess = spawn(python, ['-m', 'home_energy_sim'], { cwd: simulador, stdio: 'inherit' });

  return async () => {
    if (proceso.exitCode === null) {
      proceso.kill();
      await new Promise((resolve) => proceso.once('exit', resolve));
    }
  };
}
