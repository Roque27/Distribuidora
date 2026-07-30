# Distribuidora

## Sistema de Distribución de Productos de Consumo Masivo

Este repositorio reúne el ecosistema de proyectos y componentes orientados a digitalizar y gestionar las operaciones de una distribuidora de productos de consumo masivo.

La solución está pensada para centralizar procesos como:

- Gestión de productos y categorías.
- Control de inventario y existencias.
- Administración de clientes y proveedores.
- Registro y seguimiento de ventas y pedidos.
- Organización de las operaciones comerciales y de distribución.

El objetivo es optimizar los procesos internos, facilitar el acceso a la información y proporcionar una base escalable para la evolución de las distintas aplicaciones que conforman el sistema.

## Vista general del ecosistema

El siguiente diagrama muestra cómo se relacionan las principales áreas funcionales del sistema:

```mermaid
flowchart LR
    U[Usuarios del sistema] --> UI[Aplicaciones / Interfaces]

    UI --> AUTH[Autenticación y autorización]
    UI --> SALES[Módulo de ventas y pedidos]
    UI --> INV[Módulo de inventario]
    UI --> CATALOG[Catálogo de productos]
    UI --> CRM[Clientes y proveedores]

    SALES --> CORE[Servicios centrales del negocio]
    INV --> CORE
    CATALOG --> CORE
    CRM --> CORE
    AUTH --> CORE

    CORE --> DB[(Base de datos)]
    CORE --> REPORTS[Reportes y métricas]
    CORE --> NOTIFY[Notificaciones]

    SALES --> DELIVERY[Distribución y entregas]
    INV --> DELIVERY
```

## Interacción entre los módulos

```mermaid
sequenceDiagram
    actor V as Vendedor
    participant APP as Aplicación
    participant AUTH as Autenticación
    participant API as Servicios del negocio
    participant INV as Inventario
    participant DB as Base de datos
    participant REP as Reportes

    V->>APP: Inicia sesión
    APP->>AUTH: Validar credenciales
    AUTH-->>APP: Acceso autorizado

    V->>APP: Registra un pedido
    APP->>API: Enviar pedido
    API->>INV: Consultar disponibilidad
    INV->>DB: Leer existencias
    DB-->>INV: Stock disponible
    INV-->>API: Confirmar disponibilidad
    API->>DB: Guardar pedido y actualizar stock
    API-->>APP: Pedido confirmado
    APP-->>V: Mostrar resultado

    API->>REP: Publicar datos de operación
    REP-->>APP: Actualizar indicadores
```

## Flujo operativo principal

```mermaid
flowchart TD
    A[Alta de productos] --> B[Configuración de precios y categorías]
    B --> C[Ingreso de mercadería]
    C --> D[Actualización del inventario]
    D --> E[Registro de clientes y proveedores]
    E --> F[Creación de pedido]
    F --> G{¿Hay stock disponible?}
    G -- Sí --> H[Confirmar venta]
    H --> I[Descontar existencias]
    I --> J[Preparar distribución]
    J --> K[Entregar pedido]
    K --> L[Generar reportes]
    G -- No --> M[Informar faltante o gestionar reposición]
    M --> C
```

> **Nota:** Los diagramas representan la arquitectura funcional prevista del ecosistema. A medida que se incorporen los distintos proyectos y servicios al repositorio, podrán ajustarse para reflejar con precisión sus nombres, tecnologías e integraciones reales.

## Áreas principales

| Área | Responsabilidad |
| --- | --- |
| **Autenticación** | Gestionar usuarios, roles y permisos. |
| **Catálogo** | Administrar productos, categorías, precios y presentaciones. |
| **Ventas** | Registrar pedidos, ventas y estados de operación. |
| **Inventario** | Controlar existencias, movimientos y reposición. |
| **Clientes y proveedores** | Centralizar la información comercial y de contacto. |
| **Distribución** | Coordinar preparación, despacho y entrega de pedidos. |
| **Reportes** | Transformar los datos operativos en indicadores para la toma de decisiones. |

## Objetivos del ecosistema

- Centralizar la información de la distribuidora.
- Reducir tareas manuales y duplicación de datos.
- Mejorar el control de inventario y ventas.
- Facilitar el seguimiento de pedidos y entregas.
- Proporcionar una base modular y escalable para futuras aplicaciones.
