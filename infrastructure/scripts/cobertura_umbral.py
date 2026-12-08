"""Cobertura de líneas combinada de varios informes Cobertura y umbral mínimo (RNF-13).

Coverlet mide cada proyecto de prueba por separado; el indicador del paper es la cobertura del dominio con las pruebas
unitarias y de integración juntas. Una línea cuenta como cubierta si algún informe la ejecutó.
Uso: python cobertura_umbral.py <umbral %> informe1.xml [informe2.xml ...]   (sale con 1 por debajo del umbral)
"""

import sys
import xml.etree.ElementTree as ET


def lineas(informes):
    cubiertas = {}
    for ruta in informes:
        for clase in ET.parse(ruta).getroot().iter("class"):
            archivo = clase.get("filename", "").replace("\\", "/")
            for linea in clase.iter("line"):
                clave = (archivo, int(linea.get("number")))
                cubiertas[clave] = cubiertas.get(clave, False) or int(linea.get("hits", "0")) > 0
    return cubiertas


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2
    umbral, informes = float(argv[0]), argv[1:]
    todas = lineas(informes)
    if not todas:
        print("Los informes no tienen líneas medibles.")
        return 2
    cubiertas = sum(todas.values())
    porcentaje = 100 * cubiertas / len(todas)
    print(f"Cobertura de líneas del dominio: {porcentaje:.1f} % ({cubiertas} de {len(todas)} líneas, {len(informes)} informes); umbral {umbral:.0f} %")
    return 0 if porcentaje >= umbral else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
