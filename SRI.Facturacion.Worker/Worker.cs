namespace SRI.Facturacion.Worker;

using SRI.Facturacion.Worker.Data;
using SRI.Facturacion.Worker.Services;

public class Worker(ILogger<Worker> logger, IConfiguration configuration, SRIService sriService) : BackgroundService
{
    private readonly string _connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("No se encontró la cadena de conexión.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Microservicio SRI iniciado en .NET 10");
        var repository = new FacturaRepository(_connectionString);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var facturas = await repository.ObtenerPendientesAsync();

                foreach (var factura in facturas)
                {
                    try
                    {
                        // --- PASO 0: VALIDACIÓN DE UN SOLO DÍA ---
                        if (!EsFacturaDelDia(factura.clave_acceso))
                        {
                            logger.LogWarning("Factura {Nro} CADUCADA: Superó el límite de emisión de 24 horas.", factura.codfactura);

                            await repository.ActualizarEstadoAsync(factura.IdEnvio, factura.codfactura, factura.codempresa,
                                "CADUCADA", "SISTEMA", "No se envió el mismo día de emisión.", factura.clave_acceso);
                            continue;
                        }

                        // --- PASO 1: VERIFICAR ESTADO ACTUAL EN EL SRI ---
                        logger.LogInformation("Consultando estado de {Nro} en SRI...", factura.codfactura);
                        string consultaSRI = await sriService.AutorizarEnSRI(factura.clave_acceso);

                        if (consultaSRI.StartsWith("AUTORIZADO"))
                        {
                            var partes = consultaSRI.Split('|');
                            await repository.ActualizarEstadoAsync(factura.IdEnvio, factura.codfactura, factura.codempresa,
                                "AUTORIZADO", "PENDIENTE", $"Autorización recuperada: {partes[1]}", factura.clave_acceso);

                            logger.LogInformation("Factura {Nro} ya estaba autorizada. Base de datos actualizada.", factura.codfactura);
                            continue;
                        }

                        // --- PASO 2: LÓGICA DE ENVÍO ---
                        if (string.IsNullOrEmpty(factura.estado_sri) || factura.estado_sri == "PENDIENTE" || factura.estado_sri.Contains("DEVUELTA"))
                        {
                            logger.LogInformation("--- ENVIANDO FACTURA {Nro} ---", factura.codfactura);

                            string rutaBase = configuration["Rutas:BaseComprobantes"] ?? @"C:\Comprobantes";
                            string rutaXml = Path.Combine(rutaBase, factura.codempresa.ToString(), "Firmados", $"{factura.clave_acceso}.xml");

                            if (File.Exists(rutaXml))
                            {
                                byte[] xmlBytes = sriService.LeerXmlFirmado(rutaXml);
                                string resultadoEnvio = await sriService.EnviarAlSRI(xmlBytes);

                                if (resultadoEnvio == "RECIBIDA")
                                {
                                    await repository.ActualizarEstadoAsync(factura.IdEnvio, factura.codfactura, factura.codempresa,
                                        "RECIBIDO", "PENDIENTE", "Recibido por SRI, esperando autorización", factura.clave_acceso);
                                    logger.LogInformation("Factura {Nro} RECIBIDA correctamente.", factura.codfactura);
                                }
                                else
                                {
                                    await repository.ActualizarEstadoAsync(factura.IdEnvio, factura.codfactura, factura.codempresa,
                                        "DEVUELTA", "PENDIENTE", resultadoEnvio, factura.clave_acceso);
                                    logger.LogWarning("Factura {Nro} DEVUELTA: {Msg}", factura.codfactura, resultadoEnvio);
                                }
                            }
                            else
                            {
                                logger.LogError("Archivo no encontrado: {Ruta}", rutaXml);
                            }
                        }

                        // --- PASO 3: REINTENTO DE AUTORIZACIÓN ---
                        else if (factura.estado_sri == "RECIBIDO")
                        {
                            await repository.ActualizarEstadoAsync(factura.IdEnvio, factura.codfactura, factura.codempresa,
                                "RECIBIDO", "PENDIENTE", "Aún en procesamiento SRI...", factura.clave_acceso);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogError("Error en Factura {Nro}: {Msg}", factura.codfactura, ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error en el ciclo de procesamiento");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    /// <summary>
    /// Valida si la fecha de emisión contenida en la clave de acceso (DDMMAAAA) es de hoy.
    /// </summary>
    private bool EsFacturaDelDia(string claveAcceso)
    {
        if (string.IsNullOrEmpty(claveAcceso) || claveAcceso.Length < 8) return false;

        try
        {
            int dia = int.Parse(claveAcceso.Substring(0, 2));
            int mes = int.Parse(claveAcceso.Substring(2, 2));
            int anio = int.Parse(claveAcceso.Substring(4, 4));

            DateTime fechaEmision = new DateTime(anio, mes, dia);
            return fechaEmision.Date == DateTime.Today;
        }
        catch
        {
            return false;
        }
    }
}