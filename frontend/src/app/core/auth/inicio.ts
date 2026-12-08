/** Ruta de inicio de cada rol: el administrador no tiene menú de hogar (XVI-H-2). */
export function inicioDe(esAdmin: boolean): string {
  return esAdmin ? '/admin/users' : '/home';
}
