# Design

Modo: **Operate**. Dirección *(inferida, sin ronda de selección)*: "tablero del medidor": superficie clara y sobria
para usar en casa a cualquier hora, con la lectura de potencia como único elemento grande; la marca vive en los
detalles numéricos, no en decoración.

## Escena
Persona en su casa, de día o de noche con luz interior, mirando el celular unos segundos. Tema claro.

## Color (Restrained)
- Fondo `--color-fondo` (slate-50), superficies blancas, capa de navegación `white` con borde `slate-200`.
- Tinta `slate-900`; texto secundario `slate-600` (≥ 4,5:1 sobre blanco).
- Acento `--color-acento` (cobalto, `oklch(0.47 0.17 258)`): acciones primarias, selección y foco.
- Energía `--color-energia` (ámbar, `oklch(0.72 0.15 70)`): solo el indicador "en vivo" de potencia.
- Estados: éxito `emerald-700`, aviso `amber-800`, error `red-700`; siempre acompañados de texto.

## Tipografía
Pila del sistema (`system-ui`), una familia. Escala fija rem 1,2. Cifras con `tabular-nums`; la unidad (W, kWh) va
en un tamaño menor junto al número.

## Componentes
- Botón primario relleno de acento, secundario con borde, peligro rojo; alto mínimo 44 px; radio 0,5 rem.
- Campos con etiqueta visible arriba, error debajo en rojo con texto, `aria-invalid` y `aria-describedby`.
- Listas como filas separadas por divisores, no tarjetas anidadas.
- Íconos SVG de trazo 1,75 px dibujados en `IconComponent`.
- Navegación: barra inferior en móvil (< 768 px), barra lateral en escritorio.

## Movimiento
150–200 ms en cambios de estado; el punto "en vivo" late solo mientras hay conexión; respeta `prefers-reduced-motion`.
