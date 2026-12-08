# Servicio Python único con un sensor virtual por equipo (XVI-E). Contexto: raíz del repositorio.
FROM python:3.12-slim
ENV PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
WORKDIR /app
COPY simulator/pyproject.toml ./
COPY simulator/src ./src
RUN pip install --no-cache-dir . && useradd --system --uid 10001 simulador
USER simulador
ENTRYPOINT ["python", "-m", "home_energy_sim"]
