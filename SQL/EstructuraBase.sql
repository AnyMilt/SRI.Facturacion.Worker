USE [VentaCompleta];
GO

/* =============================================================
   ESTRUCTURA DE CONTROL PARA FACTURACIÓN ELECTRÓNICA AUTOMÁTICA
   ============================================================= */

-- 1. Crear la tabla de cola (Control Técnico y Reintentos)
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Factura_Envio_SRI]') AND type in (N'U'))
BEGIN
    CREATE TABLE [dbo].[Factura_Envio_SRI](
        [IdEnvio] [int] IDENTITY(1,1) PRIMARY KEY,
        [codfactura] [int] NOT NULL,
        [codempresa] [int] NOT NULL,
        [clave_acceso] [char](49) NOT NULL,
        [codcliente] [varchar](6) NOT NULL,
        
        -- Estados de Procesamiento
        [estado_sri] [varchar](20) DEFAULT 'PENDIENTE', -- PENDIENTE, REINTENTO, ERROR_DATO, AUTORIZADO
        [estado_correo] [varchar](20) DEFAULT 'PENDIENTE', -- PENDIENTE, ENVIADO, ERROR
        
        -- Trazabilidad y Reintentos
        [intentos] [int] DEFAULT 0,
        [max_intentos] [int] DEFAULT 5,
        [mensaje_sri] [nvarchar](max) NULL, -- Detalle para mostrar en el Dashboard C#
        
        -- Tiempos de Control
        [fecha_insercion] [datetime] DEFAULT GETDATE(),
        [fecha_ultimo_intento] [datetime] NULL,

        CONSTRAINT [FK_Envio_Factura] FOREIGN KEY ([codfactura], [codempresa]) 
        REFERENCES [dbo].[Factura] ([codfactura], [codempresa]),
        CONSTRAINT [FK_Envio_Empresa] FOREIGN KEY ([codempresa]) 
        REFERENCES [dbo].[Empresa] ([codempresa])
    );

    -- Índice para optimizar la lectura del Microservicio
    CREATE INDEX IX_SRI_Pendientes ON [dbo].[Factura_Envio_SRI] (estado_sri, fecha_ultimo_intento);
END
GO

-- 2. Trigger: Inserta automáticamente en la cola cuando se crea una factura
CREATE OR ALTER TRIGGER [dbo].[TR_Factura_A_EnvioSRI]
ON [dbo].[Factura]
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    -- Solo insertamos si no viene ya autorizada (por si acaso)
    INSERT INTO [dbo].[Factura_Envio_SRI] (codfactura, codempresa, clave_acceso, codcliente)
    SELECT 
        i.codfactura, 
        i.codempresa, 
        LEFT(i.nroautorizacion, 49), -- Extraemos la clave de acceso del string
        i.codcliente
    FROM INSERTED i
    WHERE i.nroautorizacion NOT LIKE '%|AUTORIZADO|%';
END;
GO

-- 3. SP: Entrega al Microservicio las facturas listas para enviar o reenviar correo
CREATE OR ALTER PROCEDURE [dbo].[sp_SRI_SiguienteBloque]
AS
BEGIN
    SET NOCOUNT ON;

    -- Selecciona facturas que:
    -- A. No estén autorizadas aún (Envío SRI)
    -- B. Estén autorizadas pero el correo falló (Reenvío Correo)
    SELECT TOP 50 
        e.IdEnvio,
        e.codfactura,
        e.codempresa,
        e.clave_acceso,
        e.codcliente,
        emp.nombre AS nombre_empresa,
        emp.correoelectronico AS email_remitente,
        e.intentos,
        e.estado_sri
    FROM [dbo].[Factura_Envio_SRI] e
    INNER JOIN [dbo].[Empresa] emp ON e.codempresa = emp.codempresa
    INNER JOIN [dbo].[Factura] f ON e.codfactura = f.codfactura AND e.codempresa = f.codempresa
    WHERE 
        (
            (e.estado_sri IN ('PENDIENTE', 'REINTENTO')) 
            OR 
            (e.estado_sri = 'AUTORIZADO' AND e.estado_correo IN ('PENDIENTE', 'ERROR'))
        )
        AND e.intentos < e.max_intentos
        -- Lógica de "Backoff": espera 1 minuto por cada intento realizado
        AND (e.fecha_ultimo_intento IS NULL 
             OR DATEDIFF(SECOND, e.fecha_ultimo_intento, GETDATE()) >= (e.intentos * 60))
    ORDER BY e.fecha_insercion ASC;
END;
GO

-- 4. SP: Actualiza el resultado final y sincroniza con la tabla Factura
CREATE OR ALTER PROCEDURE [dbo].[sp_SRI_ActualizarEstadoCompleto]
    @IdEnvio INT,
    @codfactura INT,
    @codempresa INT,
    @nuevoEstadoSRI VARCHAR(20),
    @nuevoEstadoCorreo VARCHAR(20),
    @mensajeSRI NVARCHAR(MAX),
    @claveAcceso VARCHAR(49)
AS
BEGIN
    SET NOCOUNT ON;

    -- 1. Actualizamos el registro de la cola
    UPDATE [dbo].[Factura_Envio_SRI]
    SET estado_sri = @nuevoEstadoSRI,
        estado_correo = @nuevoEstadoCorreo,
        mensaje_sri = @mensajeSRI,
        fecha_ultimo_intento = GETDATE(),
        intentos = intentos + 1
    WHERE IdEnvio = @IdEnvio;

    -- 2. Sincronizamos con tu tabla principal Factura si hay un cambio de estado definitivo
    -- Formato: ClaveAcceso|ESTADO|FechaISO|
    IF @nuevoEstadoSRI = 'AUTORIZADO' OR @nuevoEstadoSRI = 'ERROR_DATO'
    BEGIN
        DECLARE @statusPipe VARCHAR(20) = CASE WHEN @nuevoEstadoSRI = 'AUTORIZADO' THEN 'AUTORIZADO' ELSE 'NO AUTORIZADO' END;
        DECLARE @fechaStr VARCHAR(50) = FORMAT(GETDATE(), 'yyyy-MM-ddTHH:mm:ssK');

        UPDATE [dbo].[Factura]
        SET nroautorizacion = @claveAcceso + '|' + @statusPipe + '|' + @fechaStr + '|'
        WHERE codfactura = @codfactura AND codempresa = @codempresa;
    END
END;
GO