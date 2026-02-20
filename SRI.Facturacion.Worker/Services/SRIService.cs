using System.ServiceModel;
using Microsoft.Extensions.Configuration;
using System.Linq;
using System.IO;
using ProxyRecepcion;    // Namespace de la 1era referencia
using ProxyAutorizacion; // Namespace de la 2da referencia

namespace SRI.Facturacion.Worker.Services;

public class SRIService(IConfiguration config)
{
    public async Task<string> EnviarAlSRI(byte[] xmlBytes)
    {
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;

        int ambiente = config.GetValue<int>("SRI:Ambiente");
        string url = ambiente == 1
            ? config["SRI:RecepcionPruebas"]
            : config["SRI:RecepcionProduccion"];

        var binding = new BasicHttpBinding(BasicHttpSecurityMode.Transport)
        {
            MaxReceivedMessageSize = 2147483647,
            MaxBufferSize = 2147483647
        };

        var endpoint = new EndpointAddress(url);
        using var client = new RecepcionComprobantesOfflineClient(binding, endpoint);

        try
        {
            var respuesta = await client.validarComprobanteAsync(xmlBytes);
            var resultadoReal = respuesta.RespuestaRecepcionComprobante;

            if (resultadoReal == null) return "ERROR: El SRI no devolvió datos.";

            if (resultadoReal.estado == "RECIBIDA")
            {
                return "RECIBIDA";
            }
            else
            {
                var errores = string.Join(" | ", resultadoReal.comprobantes
                                .SelectMany(c => c.mensajes)
                                .Select(m => $"{m.identificador}: {m.mensaje1}"));

                return $"DEVUELTA: {errores}";
            }
        }
        catch (FaultException fault)
        {
            return $"ERROR_SOAP: {fault.Code.Name} - {fault.Reason}";
        }
        catch (Exception ex)
        {
            return $"ERROR_SISTEMA: {ex.Message}";
        }
    }

    public async Task<string> AutorizarEnSRI(string claveAcceso)
    {
        int ambiente = config.GetValue<int>("SRI:Ambiente");
        string url = ambiente == 1
            ? config["SRI:AutorizacionPruebas"]
            : config["SRI:AutorizacionProduccion"];

        var binding = new BasicHttpBinding(BasicHttpSecurityMode.Transport);
        var endpoint = new EndpointAddress(url);

        using var client = new AutorizacionComprobantesOfflineClient(binding, endpoint);

        try
        {
            var respuesta = await client.autorizacionComprobanteAsync(claveAcceso);
            var resultadoReal = respuesta.RespuestaAutorizacionComprobante;

            // Importante: Si no hay autorizaciones, devolvemos un código claro para el Worker
            if (resultadoReal == null || resultadoReal.autorizaciones == null || resultadoReal.autorizaciones.Length == 0)
                return "NO_ENCONTRADO";

            var autorizacion = resultadoReal.autorizaciones[0];

            if (autorizacion.estado == "AUTORIZADO")
            {
                return $"AUTORIZADO|{autorizacion.numeroAutorizacion}|{autorizacion.fechaAutorizacion}";
            }
            else
            {
                var errores = string.Join(" | ", autorizacion.mensajes.Select(m => $"{m.identificador}: {m.mensaje1}"));
                return $"RECHAZADO: {errores}";
            }
        }
        catch (Exception ex)
        {
            return $"ERROR_AUTORIZACION: {ex.Message}";
        }
    }

    public byte[] LeerXmlFirmado(string rutaArchivo)
    {
        if (!File.Exists(rutaArchivo))
        {
            throw new FileNotFoundException($"No se encontró el archivo XML en: {rutaArchivo}");
        }
        return File.ReadAllBytes(rutaArchivo);
    }
}