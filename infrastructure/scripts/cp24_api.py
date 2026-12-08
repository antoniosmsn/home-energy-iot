"""Comprobaciones HTTP de CP-24 contra el despliegue de Compose, solo con la biblioteca estándar.

Uso: python cp24_api.py <base https> <ca.crt> <estado.json> crear|persistencia
  crear         registra una cuenta, agrega un equipo, espera su primera medición (≤ 30 s), verifica el WebSocket
                del hub a través de Nginx y guarda las credenciales en estado.json.
  persistencia  tras reiniciar el stack: la misma cuenta inicia sesión y el equipo conserva su última lectura.
La validación TLS usa la CA local; nunca se desactiva.
"""

import base64
import json
import os
import socket
import ssl
import sys
import time
import urllib.error
import urllib.request
from urllib.parse import urlsplit


def pedir(base, ctx, metodo, ruta, cuerpo=None, token=None):
    datos = None if cuerpo is None else json.dumps(cuerpo).encode()
    req = urllib.request.Request(base + ruta, data=datos, method=metodo)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req, context=ctx, timeout=15) as r:
            texto = r.read().decode()
            return r.status, (json.loads(texto) if texto else None)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()


def entrar(base, ctx, correo, contrasena):
    estado, r = pedir(base, ctx, "POST", "/api/v1/auth/login", {"correo": correo, "contrasena": contrasena})
    assert estado == 200, f"login: {estado} {r}"
    return r["accessToken"]


def websocket_del_hub(base, ctx, token):
    """Negocia la conexión de SignalR y comprueba que Nginx acepta el Upgrade (101) en /hubs/energy."""
    estado, neg = pedir(base, ctx, "POST", "/hubs/energy/negotiate?negotiateVersion=1", {}, token)
    assert estado == 200, f"negotiate: {estado} {neg}"
    assert any(t["transport"] == "WebSockets" for t in neg["availableTransports"]), neg
    u = urlsplit(base)
    ruta = f"/hubs/energy?id={neg['connectionToken']}&access_token={token}"
    clave = base64.b64encode(os.urandom(16)).decode()
    with socket.create_connection((u.hostname, u.port or 443), timeout=10) as crudo:
        with ctx.wrap_socket(crudo, server_hostname=u.hostname) as s:
            s.sendall((f"GET {ruta} HTTP/1.1\r\nHost: {u.netloc}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                       f"Sec-WebSocket-Key: {clave}\r\nSec-WebSocket-Version: 13\r\n\r\n").encode())
            linea = s.recv(1024).decode(errors="replace").split("\r\n", 1)[0]
    assert " 101 " in linea, f"el hub no cambió a WebSocket: {linea}"


def crear(base, ctx, archivo):
    correo = f"cp24.{int(time.time())}@example.com"
    contrasena = "una frase larga de prueba cp24"
    estado, r = pedir(base, ctx, "POST", "/api/v1/auth/register",
                      {"nombre": "Prueba CP-24", "correo": correo, "contrasena": contrasena, "aceptaPrivacidad": True})
    assert estado == 201, f"registro: {estado} {r}"
    token = entrar(base, ctx, correo, contrasena)
    estado, tipos = pedir(base, ctx, "GET", "/api/v1/device-types", token=token)
    tipo = next(t["tipoId"] for t in tipos if t["nombre"] == "Refrigeradora")
    estado, d = pedir(base, ctx, "POST", "/api/v1/devices", {"nombre": "Refri CP-24", "tipoId": tipo, "habitacion": "Cocina"}, token)
    assert estado == 201, f"alta del equipo: {estado} {d}"
    limite = time.time() + 30
    while True:
        _, e = pedir(base, ctx, "GET", f"/api/v1/devices/{d['dispositivoId']}", token=token)
        if e.get("ultimaLecturaUtc"):
            break
        assert time.time() < limite, "sin medición en 30 s"
        time.sleep(2)
    websocket_del_hub(base, ctx, token)
    with open(archivo, "w", encoding="utf-8") as f:
        json.dump({"correo": correo, "contrasena": contrasena, "dispositivoId": d["dispositivoId"]}, f)
    print(f"ok: cuenta, equipo {d['dispositivoId']} con lectura {e['ultimaLecturaUtc']} y WebSocket del hub")


def persistencia(base, ctx, archivo):
    with open(archivo, encoding="utf-8") as f:
        s = json.load(f)
    token = entrar(base, ctx, s["correo"], s["contrasena"])
    estado, e = pedir(base, ctx, "GET", f"/api/v1/devices/{s['dispositivoId']}", token=token)
    assert estado == 200 and e.get("ultimaLecturaUtc"), f"equipo tras reiniciar: {estado} {e}"
    print(f"ok: la cuenta inicia sesión y el equipo {s['dispositivoId']} conserva su lectura")


if __name__ == "__main__":
    base, ca, archivo, accion = sys.argv[1:5]
    contexto = ssl.create_default_context(cafile=ca)
    {"crear": crear, "persistencia": persistencia}[accion](base.rstrip("/"), contexto, archivo)
