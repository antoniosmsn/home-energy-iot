import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { requerida } from './sesion';

const REPO = path.resolve(__dirname, '../..');

/**
 * Ejecuta una consulta de solo lectura en la base que usa el backend (SQL_DATABASE) con el sqlcmd del contenedor de
 * desarrollo y devuelve las filas como texto, una por línea y columnas separadas por «|». Sirve para medir lo que la
 * interfaz no muestra (p. ej. el instante de recepción de la muestra que superó el límite).
 */
export function consultar(sql: string): string[] {
  const salida = execFileSync(
    'docker',
    ['compose', '-f', 'docker-compose.dev.yml', 'exec', '-T', 'sqlserver', '/opt/mssql-tools18/bin/sqlcmd', '-C', '-S', 'localhost',
      '-U', 'sa', '-P', requerida('SQL_SA_PASSWORD'), '-d', requerida('SQL_DATABASE'), '-h', '-1', '-W', '-s', '|', '-b',
      '-Q', `SET NOCOUNT ON; ${sql}`],
    { cwd: REPO, encoding: 'utf8', timeout: 30_000 },
  );
  return salida.split(/\r?\n/).map((l) => l.trim()).filter((l) => l.length > 0);
}

/** «2026-12-08T16:04:05.123» (UTC sin zona, como lo guarda datetime2) → milisegundos. */
export const msUtc = (valor: string) => Date.parse(valor.endsWith('Z') ? valor : `${valor}Z`);
