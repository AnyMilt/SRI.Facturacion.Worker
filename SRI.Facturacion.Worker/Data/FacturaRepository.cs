using Dapper;
using Microsoft.Data.SqlClient;
using System.Data;

namespace SRI.Facturacion.Worker.Data;

public class FacturaRepository
{
    private readonly string _connectionString;

    public FacturaRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    // Lee las facturas pendientes usando el SP
    public async Task<IEnumerable<FacturaPendiente>> ObtenerPendientesAsync()
    {
        using var connection = new SqlConnection(_connectionString);
        // Dapper mapea automáticamente las columnas del SP a las propiedades de la clase
        return await connection.QueryAsync<FacturaPendiente>(
            "sp_SRI_SiguienteBloque",
            commandType: CommandType.StoredProcedure
        );
    }

    // Actualiza el estado usando el SP de cierre
    public async Task ActualizarEstadoAsync(int idEnvio, int codFactura, int codEmpresa,
        string estadoSri, string estadoCorreo, string mensaje, string clave)
    {
        using var connection = new SqlConnection(_connectionString);
        var parametros = new
        {
            IdEnvio = idEnvio,
            codfactura = codFactura,
            codempresa = codEmpresa,
            nuevoEstadoSRI = estadoSri,
            nuevoEstadoCorreo = estadoCorreo,
            mensajeSRI = mensaje,
            claveAcceso = clave
        };

        await connection.ExecuteAsync(
            "sp_SRI_ActualizarEstadoCompleto",
            parametros,
            commandType: CommandType.StoredProcedure
        );
    }
}