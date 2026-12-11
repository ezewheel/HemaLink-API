# HemaLink

HemaLink es una plataforma web que busca facilitar la conexión entre donantes de sangre y hospitales.

Permite publicar y buscar campañas de donación, reservar turnos y gestionar solicitudes según el rol de cada usuario: donante, solicitante, moderador o administrador.

El proyecto está dividido en dos repositorios:

- **HemaLink-API:** backend desarrollado con ASP.NET Core 10, C# y PostgreSQL.
- **HemaLink-Web:** frontend desarrollado con React 19 y Vite.

## Requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0)
- PostgreSQL o Docker
- Node.js y npm
- `dotnet-ef` para inicializar la base de datos

Instalar `dotnet-ef`:

```bash
dotnet tool install --global dotnet-ef --version 10.0.15
```

## Instalación y ejecución

### Backend

#### Base de datos

La cadena de conexión se encuentra en `HemaLink-API/WebAPI/appsettings.json`:

```text
Host=localhost;Port=5432;Database=DonationsDb;Username=donations_user;Password=password
```

Para levantar PostgreSQL 18 con Docker, desde la carpeta `HemaLink-API`:

```bash
docker compose up -d
```

El archivo `docker-compose.yml` ya usa las mismas credenciales que la cadena de conexión y guarda los datos en un volumen. Para borrar la base y empezar de cero: `docker compose down -v`.

Si ya tenés PostgreSQL instalado, podés crear la base de datos y el usuario manualmente:

```sql
CREATE USER donations_user WITH PASSWORD 'password';
CREATE DATABASE DonationsDb OWNER donations_user;
```

#### Configuración

La clave para firmar los tokens JWT (`Authentication:SecretForKey`) no está en `appsettings.json`. En desarrollo se usa la de `appsettings.Development.json`, y en producción se configura como variable de entorno (`Authentication__SecretForKey`), con al menos 32 caracteres. Si falta, la API no arranca.

Los correos se envían con Azure Communication Services Email. Para habilitarlos en local, configurar la connection string del recurso de Communication Services y la dirección remitente (la `MailFrom` del dominio conectado) desde la carpeta `HemaLink-API`:

```bash
dotnet user-secrets set "Email:ConnectionString" "endpoint=https://...;accesskey=..." --project WebAPI
dotnet user-secrets set "Email:SenderAddress" "DoNotReply@xxxx.azurecomm.net" --project WebAPI
```

En producción se configuran como variables de entorno (`Email__ConnectionString` y `Email__SenderAddress`).

Los correos salen en segundo plano, de a uno y sin pasar el límite de envíos de Azure (`Email:MaxPerMinute` y `Email:MaxPerHour`). Los valores por defecto son conservadores, para el dominio gestionado por Azure.

Sin esta configuración, la API inicia normalmente, pero no se envían los correos de confirmación, cancelación o actualización de solicitudes.

`Frontend:BaseUrl` es la URL del frontend que se usa en el enlace para cancelar un turno. En desarrollo apunta a `http://localhost:5173`.

#### Migraciones y arranque

Desde la carpeta `HemaLink-API`, ejecutar:

```bash
dotnet restore WebAPI.sln
dotnet ef database update --project Infrastructure --startup-project WebAPI
dotnet run --project WebAPI --launch-profile http
```

La API queda disponible en `http://localhost:5165`.

Otros endpoints útiles:

- Swagger: http://localhost:5165/swagger
- Health check: http://localhost:5165/api/health

Swagger está disponible en el entorno Development.

#### Pruebas

Las pruebas levantan la API en memoria contra el mismo PostgreSQL de desarrollo, en una base aparte (`HemaLinkTests`) que se borra y se vuelve a crear en cada corrida. Con la base levantada, desde la carpeta `HemaLink-API`:

```bash
dotnet test Tests/Tests.csproj
```

Cubren reservas, cancelaciones y ediciones simultáneas, campañas vencidas y permisos. En GitHub Actions corren antes de cada deploy: si alguna falla, no se despliega.

#### Usuarios de prueba

Las migraciones solo crean las tablas. Los datos demo (cuentas, hospitales, donantes, campañas y turnos) los carga la API al arrancar, cuando `DemoData:Enabled` es `true`. En Development está activado por defecto en `appsettings.Development.json`, y en producción se activa con la variable de entorno `DemoData__Enabled=true`.

Las fechas de las campañas son relativas al momento de la carga, así que siempre hay campañas abiertas. Los datos se regeneran cada 24 horas: **eso borra todos los datos de la base**, incluidos los que se hayan creado desde la app.

Cuentas demo, todas con la contraseña `Demo1234!`:

| Email | Rol |
| --- | --- |
| `admin@example.com` | Administrador |
| `mod@example.com` | Moderador |
| `heca@example.com` | Solicitante aprobado |
| `centenario@example.com` | Solicitante pendiente de aprobación (no puede iniciar sesión hasta que lo aprueben) |

#### Autenticación

El login devuelve un token JWT que debe enviarse en las solicitudes a endpoints protegidos:

```http
Authorization: Bearer <token>
```

Desde Swagger se puede ingresar el token utilizando el esquema de autorización `DonationsAPI`.

#### CORS

Los orígenes permitidos se leen de `Cors:AllowedOrigins`, separados por comas. En desarrollo, `appsettings.Development.json` ya permite `http://localhost:5173`. En producción se configura como variable de entorno (`Cors__AllowedOrigins`) con el dominio del frontend, sin `/` al final.

### Frontend

Desde la carpeta `HemaLink-Web`, instalar las dependencias:

```bash
npm install
```

Crear un archivo `.env.local` en la raíz del proyecto:

```env
VITE_API_URL=http://localhost:5165
```

Iniciar el servidor de desarrollo:

```bash
npm run dev
```

La aplicación queda disponible en `http://localhost:5173`.

Otros comandos:

```bash
npm run build
npm run preview
npm run lint
```

- `build`: genera la versión de producción en `dist/`.
- `preview`: permite probar localmente el build.
- `lint`: ejecuta ESLint.

## Despliegue

El proyecto utiliza GitHub Actions para automatizar el despliegue.

- **Backend:** se despliega en Azure Web App (`hemalink-api`) al realizar un push a `master`. Workflow: `.github/workflows/master_hemalink-api.yml`.
- **Frontend:** se despliega en Azure Static Web Apps al realizar un push a `main`. Workflow: `.github/workflows/azure-static-web-apps-lively-stone-0a3327e0f.yml`.

La variable `VITE_API_URL` se configura en el workflow del frontend.

## Tecnologías

- C#
- .NET 10
- ASP.NET Core Web API
- PostgreSQL
- Entity Framework Core
- JWT y BCrypt
- Azure Communication Services Email
- Polly
- Swagger
- React 19
- Vite
- React Router
- Context API
- CoreUI y Bootstrap
- GitHub Actions
- Azure Web App
- Azure Static Web Apps