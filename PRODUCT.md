# Product

<!-- impeccable:product-schema 1 -->

> Registro inferido del paper (`docs/paper/`, secciones XI, XII y XVI-H) sin entrevista: la persona usuaria pidió
> terminar la construcción de forma autónoma. Los puntos marcados *(inferido)* requieren confirmación.

## Platform

web

## Users
- **Persona usuaria del hogar:** revisa desde el celular, en casa, cuánto consume su hogar ahora, registra sus equipos
  y (en incrementos posteriores) consulta histórico, alertas y recomendaciones.
- **Administrador:** gestiona cuentas, catálogo de tipos de dispositivo, salud del sistema y bitácora, sin ver datos
  de consumo de los hogares (RF-34).

## Product Purpose
Monitorear el consumo eléctrico del hogar con sensores IoT (simulados en este proyecto) para que la persona entienda
en qué se va la energía y pueda reducirla. Éxito: lectura actual visible en tiempo real (≤ 5 s, RNF-01) y tareas
básicas completables sin ayuda (RNF-11).

## Operating Context
PWA en español para Costa Rica: formato es-CR, unidades W y kWh separadas, moneda CRC, hora America/Costa_Rica.
Todos los datos de esta versión son simulados y la interfaz lo dice.

## Capabilities and Constraints
- Incremento 1: cuenta (registro con aviso de privacidad, login, recuperación, eliminación), equipos y administración.
- Consumo, alertas, simulación y control remoto llegan en incrementos 2 y 3.
- No se permite editar, controlar ni encolar acciones sin conexión; el service worker solo guarda recursos estáticos.

## Evidence on Hand
No hay logotipo, marca ni fotografías. No hay pruebas de usuario ni testimonios: no se inventan.

## Product Principles
1. Un equipo sin lectura nunca se muestra como 0 W.
2. Los estados (carga, vacío, error, sin conexión, desactualizado) se dicen con texto, no solo con color.
3. La administración no ve consumo de los hogares.
4. Los datos simulados se rotulan como tales.

## Accessibility & Inclusion
Teclado completo, foco visible, etiquetas, contraste 4,5:1 y áreas táctiles de al menos 44 px (XVI-H).
