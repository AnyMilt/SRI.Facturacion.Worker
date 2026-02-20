using System;
using System.Collections.Generic;
using System.Text;

namespace SRI.Facturacion.Worker
{
    public class FacturaPendiente
    {
        public int IdEnvio { get; set; }
        public int codfactura { get; set; }
        public int codempresa { get; set; }
        public string clave_acceso { get; set; }
        public string codcliente { get; set; }
        public string nombre_empresa { get; set; }
        public string email_remitente { get; set; }
        public int intentos { get; set; }
        public string estado_sri { get; set; }
    }
}
