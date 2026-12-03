# Minecraft Backup Manager

[English](README.md) | [Español](README.es.md)

Herramienta de gestión de copias de seguridad y restauraciones para servidores Minecraft Java Edition en Windows.

Minecraft Backup Manager es una aplicación de consola para Windows diseñada para simplificar y automatizar los flujos de copia de seguridad y restauración de servidores Minecraft Java Edition.

La aplicación se comunica con los servidores Minecraft mediante **RCON** para coordinar operaciones seguras antes de cada respaldo, y utiliza **Restic** como motor de copias de seguridad.

## Tabla de contenidos

- [Características](#características)
- [Uso](#uso)
- [Cómo funcionan los respaldos](#cómo-funcionan-los-respaldos)
- [Tipos de respaldo y retención](#tipos-de-respaldo-y-retención)
- [Estado del proyecto](#estado-del-proyecto)
- [Arquitectura](#arquitectura)
- [Tecnologías](#tecnologías)
- [Requisitos](#requisitos)
- [Licencia](#licencia)

## Características

Las características se agrupan según su estado de desarrollo actual. Las características implementadas están cubiertas por pruebas automatizadas siempre que es posible y se prueban a mano en la consola.

### Implementado

**Infraestructura base**
- Configuración persistente de la aplicación en JSON, con validación y versión de esquema.
- Gestión centralizada de las rutas de la aplicación.
- Registro por categorías con varios niveles de gravedad.
- Almacenamiento seguro de credenciales con la API de protección de datos de Windows (DPAPI).

**Integración con el servidor Minecraft**
- Cliente RCON implementado desde cero: conexión, autenticación, ejecución asíncrona de comandos, tiempos de espera, y serialización y deserialización de paquetes.
- Preparación del servidor para los respaldos: desactivar temporalmente el guardado automático y volcar a disco los datos pendientes del mundo. El guardado automático siempre se reactiva después, incluso si el respaldo falla o se cancela.
- Detección de servidor apagado: si la conexión RCON es rechazada, la aplicación comprueba el archivo `session.lock` del mundo. Si el mundo está libre, el respaldo se hace sin RCON; si está bloqueado, se informa de un error claro.

**Motor de respaldos (Restic)**
- Integración con Restic: inicialización y comprobación del repositorio, respaldo, listado de snapshots, limpieza de bloqueos obsoletos, retención (`forget`) y compactación (`prune`).
- Snapshots cifrados, deduplicados y versionados, etiquetados según el tipo de respaldo.
- Ejecutable de Restic incluido o personalizado.
- Los archivos bloqueados no interrumpen un respaldo: el snapshot se crea y los archivos que no se pudieron leer se informan como advertencias.

**Coordinación de respaldos**
- Un solo respaldo a la vez, con informes estructurados para cada resultado (completado, completado con advertencias, fallido, ya en curso, omitido).
- Política de retención según el tipo de respaldo (consulta [Tipos de respaldo y retención](#tipos-de-respaldo-y-retención)).
- Opción para omitir los respaldos automáticos mientras el servidor está apagado.

**Programación automática**
- Planificador por hora integrado, en el minuto :00 por defecto. Arranca solo cuando la configuración está completa y únicamente funciona mientras la aplicación está abierta.
- El tipo de cada respaldo automático (semanal, diario o por hora) se elige a partir de los snapshots existentes.
- Los respaldos automáticos se pueden pausar y reanudar. La pausa solo se guarda en memoria, así que al reiniciar la aplicación se reactivan.
- Los ciclos perdidos mientras el equipo estaba apagado o suspendido se omiten, no se recuperan.
- Los problemas que impiden un ciclo automático, como un repositorio no disponible, se informan como avisos.
- Los respaldos automáticos se frenan un instante mientras se guarda la configuración, para que un cambio de configuración nunca cancele un respaldo en curso.

**Interfaz de consola**
- Configuración inicial: carpeta del servidor, carpeta del repositorio de copias, conexión RCON y contraseñas. El repositorio se comprueba y se crea si no existe.
- Menú de configuración: carpeta del servidor, carpeta del repositorio, conexión RCON, contraseñas, respaldos automáticos con el servidor apagado, número de copias por hora que se conservan y comprobación del repositorio. No se aceptan cambios mientras hay un respaldo en curso.
- Menú de copias de seguridad: respaldos inicial y manual con un informe del resultado (archivos, datos añadidos y duración), estado de los respaldos automáticos, y pausa o reanudación.
- Menú principal: muestra los cinco avisos más recientes de los respaldos automáticos y si están en pausa. Pulsar ENTER lo actualiza.
- Cierre seguro: Ctrl+C solo copia texto y nunca cierra la aplicación. Salir pide confirmación y avisa si hay un respaldo en curso. Cerrar la ventana detiene todo en orden.
- Solo puede haber una instancia de la aplicación por sesión de Windows.

### En desarrollo

**Gestión de restauraciones**
- Restaurar respaldos completos del servidor.
- Seleccionar snapshots concretos para restaurar.
- Crear respaldos previos a la restauración.
- Validar las operaciones de restauración y comprobar la integridad del repositorio para ayudar a reducir el riesgo de pérdida de datos.

El menú de restauraciones es por ahora un marcador de posición.

### Planificado

**Funcionamiento en segundo plano**
- Seguir funcionando en el área de notificaciones para que los respaldos automáticos continúen al cerrar la ventana.
- Iniciar automáticamente con Windows.

**Mantenimiento**
- Gestión del tamaño de los registros.

## Uso

1. Coloca `restic.exe` en una carpeta `Tools` junto al ejecutable y activa RCON en el `server.properties` del servidor (consulta [Requisitos](#requisitos)).
2. En el primer uso, la configuración pide la carpeta del servidor, la carpeta del repositorio (preferiblemente en otro disco), el host y el puerto RCON, la contraseña RCON y la contraseña del repositorio.
3. Opcionalmente, crea un respaldo inicial desde el menú de copias. Nunca se borra automáticamente.
4. Deja la aplicación abierta: los respaldos automáticos se hacen cada hora mientras esté abierta.
5. Sal con la opción 0 del menú principal. Cerrar la ventana también detiene todo en orden, pero Windows le da a la aplicación solo unos segundos para hacerlo.

Menú principal:

| Opción | Descripción |
| --- | --- |
| 1. Configuración | Ver y cambiar los ajustes y las contraseñas. |
| 2. Copias de seguridad | Crear respaldos inicial y manual, ver el estado de los respaldos automáticos, pausarlos o reanudarlos. |
| 3. Restauraciones | En desarrollo. |
| 4. Información | Información de la aplicación. |
| 0. Salir | Cerrar la aplicación, pidiendo confirmación. |

Los datos de la aplicación se guardan en `%LOCALAPPDATA%\Minecraft Backup Manager\`:

- `config.json`: ajustes de la aplicación.
- `credentials.dat`: contraseñas de RCON y del repositorio, cifradas con DPAPI.
- `prune-state.json`: estado de la compactación diaria del repositorio.
- `Logs\`: `application.log` y `backup.log`.

## Cómo funcionan los respaldos

1. El repositorio de Restic se comprueba antes de tocar el servidor.
2. La aplicación se conecta al servidor mediante RCON.
3. Se desactiva el guardado automático (`save-off`) y se escriben en disco los datos pendientes del mundo (`save-all flush`).
4. Restic crea un snapshot de la carpeta del servidor.
5. Se reactiva el guardado automático (`save-on`). Esto siempre ocurre, incluso si hay un error o se cancela el respaldo.
6. Se aplica la política de retención a los respaldos automáticos.
7. El resultado se informa y se anota en el registro de respaldos.

Si el servidor está apagado, se omiten los pasos 2, 3 y 5 y el respaldo se hace directamente, tras confirmar que el mundo no está en uso.

## Tipos de respaldo y retención

Cada snapshot se etiqueta con su tipo:

| Tipo | Cuándo se crea | Retención |
| --- | --- | --- |
| `initial` | A petición, recomendado justo después de la configuración | Nunca se borra automáticamente |
| `manual` | A petición | Nunca se borra automáticamente |
| `hourly` | Automáticamente, cuando no toca uno semanal ni diario | Los últimos 6 por defecto (de 1 a 24) |
| `daily` | Primer respaldo automático de cada día | Los últimos 7 por defecto (hasta 7) |
| `weekly` | Primer respaldo automático de cada semana (de lunes a domingo) | Los últimos 4 por defecto (hasta 4) |

Los snapshots antiguos se eliminan después de cada respaldo automático, y el repositorio se compacta como máximo una vez al día. El número de copias que se conservan se guarda en el archivo de configuración.

## Estado del proyecto

🚧 **En desarrollo**

La infraestructura base, la integración RCON con Minecraft, la integración con Restic, el motor de respaldos y programación, y los menús de consola de configuración y copias de seguridad están implementados y se pueden usar. El flujo de restauración sigue en desarrollo. Las características y la documentación pueden cambiar a medida que avance el proyecto.

## Arquitectura

La aplicación se organiza en componentes con responsabilidades distintas:

| Componente | Responsabilidad |
| --- | --- |
| `Core` | Arranque y coordinación de la aplicación, y los servicios que dependen de la configuración. |
| `UI` | Menús de consola, configuración inicial y avisos de los respaldos automáticos. |
| `Configuration` | Carga, guardado y validación de los ajustes de la aplicación. |
| `Infrastructure` | Rutas centralizadas de la aplicación y servicios de infraestructura. |
| `Logging` | Registro de la aplicación por categorías. |
| `Security` | Almacenamiento seguro de las credenciales sensibles. |
| `Minecraft` | Comunicación RCON, preparación del servidor para los respaldos y detección de servidor apagado. |
| `Restic` | Ejecución e interpretación de las operaciones de Restic. |
| `Backup` | Coordinación de respaldos, retención, selección del tipo de respaldo y programación. |

Las pruebas automatizadas se mantienen en el proyecto `MinecraftBackupManager.Tests`.

## Tecnologías

- **Lenguaje:** C#
- **Framework:** .NET 10
- **IDE:** Visual Studio 2022
- **Comunicación con el servidor:** Minecraft RCON
- **Protección de credenciales:** API de protección de datos de Windows (DPAPI)
- **Motor de respaldos:** Restic
- **Pruebas:** MSTest

## Requisitos

- Sistema operativo Windows.
- Runtime de .NET 10.
- Un servidor Minecraft Java Edition con RCON activado y configurado (`enable-rcon=true` en `server.properties`).
- El ejecutable de Restic, desarrollado y probado con la versión 0.19.1. La aplicación busca `Tools\restic.exe` junto al ejecutable, o usa una ruta personalizada indicada en la configuración. El ejecutable no se incluye en este repositorio.
- Una ubicación para el repositorio de copias fuera de la carpeta del servidor, preferiblemente en otro disco.

> **Importante:** la contraseña del repositorio de Restic se guarda únicamente en el archivo cifrado de credenciales de la aplicación. Sin ella no se pueden abrir las copias, así que guarda una copia en un lugar seguro.

## Licencia

Este proyecto está bajo la [licencia MIT](LICENSE).

Copyright © 2026 Mateo Noriega.
