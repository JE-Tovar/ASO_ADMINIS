namespace ASO_ADMINIS.Desktop.Services;

/// <summary>
/// Catalogo de los permisos que existen, en formato "Modulo.Accion".
///
/// Los comandos los piden por cadena, y <c>CrudViewModelBase</c> arma tres por submodulo
/// interpolando <c>ModuloPermiso</c>. Tener el catalogo escrito en un solo sitio es lo que
/// permite revisar la matriz de un vistazo y detectar un permiso huerfano.
///
/// Los permisos de navegacion llevan el prefijo <c>Ver.</c> y su sufijo es la clave del
/// submodulo en <c>Navigation/ModuloCatalogo.cs</c>, para que no puedan desincronizarse.
///
/// PROVISIONAL: este es el scaffold genérico de ASO. Solo trae los permisos del armazón
/// (usuarios, peticiones, organización) y los de los dos módulos de ejemplo (Finanzas ·
/// Cuentas por Pagar y Banco, e Inventario). Cada módulo de negocio nuevo agrega su propia
/// clase aquí siguiendo el mismo patrón — ver la receta en CLAUDE.md.
/// </summary>
public static class Permisos
{
    public const string PrefijoVer = "Ver.";

    /// <summary>Permiso de navegacion de una clave de modulo o submodulo.</summary>
    public static string Ver(string clave) => PrefijoVer + clave;

    public static class Proveedores
    {
        public const string Crear = "Proveedores.Crear";
        public const string Editar = "Proveedores.Editar";
        public const string Eliminar = "Proveedores.Eliminar";
    }

    public static class FacturasProveedor
    {
        public const string Crear = "FacturasProveedor.Crear";
        public const string Editar = "FacturasProveedor.Editar";
        public const string Eliminar = "FacturasProveedor.Eliminar";
    }

    public static class Finanzas
    {
        public const string Pagar = "Finanzas.Pagar";
        public const string Anular = "Finanzas.Anular";
    }

    /// <summary>
    /// Gastos varios: registrar uno mueve dinero (y puede asentar en Banco), así que va con
    /// Supervisor. Anularlo usa <see cref="Finanzas.Anular"/>, como el resto de Finanzas.
    /// </summary>
    public static class GastosVarios
    {
        public const string Crear = "GastosVarios.Crear";
        public const string GestionarConceptos = "GastosFijos.GestionarConceptos";
    }

    /// <summary>
    /// El libro de banco: los movimientos que se teclean a mano. Los que nacen de un pago no
    /// piden permiso propio — ya lo guarda <see cref="Finanzas.Pagar"/>, y exigir otro más
    /// dejaría pagar la factura sin que el dinero apareciera en el libro.
    /// </summary>
    public static class CuentasPorCobrar
    {
        public const string Cobrar = "CuentasPorCobrar.Cobrar";
        public const string AnularCobro = "CuentasPorCobrar.AnularCobro";
        public const string AplicarSaldo = "CuentasPorCobrar.AplicarSaldo";
        public const string GestionarCargos = "CuentasPorCobrar.GestionarCargos";
        public const string GestionarIslr = "CuentasPorCobrar.GestionarIslr";
    }

    public static class Banco
    {
        public const string Crear = "Banco.Crear";
        public const string Editar = "Banco.Editar";
        public const string Eliminar = "Banco.Eliminar";
        public const string Conciliar = "Banco.Conciliar";
        public const string Anular = "Banco.Anular";
        public const string Transferir = "Banco.Transferir";
    }

    /// <summary>
    /// El catálogo de cuentas de la organización. Se llama "CuentasBancarias" y no "Cuentas"
    /// para no chocar con el vocabulario de otros módulos financieros que se agreguen después
    /// (Cuentas por Cobrar, por ejemplo).
    /// </summary>
    public static class CuentasBancarias
    {
        public const string Crear = "CuentasBancarias.Crear";
        public const string Editar = "CuentasBancarias.Editar";
        public const string Eliminar = "CuentasBancarias.Eliminar";
    }

    /// <summary>Catálogo de artículos del almacén (Inventario · Almacén).</summary>
    public static class Articulos
    {
        public const string Crear = "Articulos.Crear";
        public const string Editar = "Articulos.Editar";
        public const string Eliminar = "Articulos.Eliminar";
    }


    /// <summary>
    /// Catálogo de servicios (Ventas · Servicios). Mismo nivel que <see cref="Articulos"/>:
    /// fijar el precio de lo que se factura.
    /// </summary>
    public static class Servicios
    {
        public const string Crear = "Servicios.Crear";
        public const string Editar = "Servicios.Editar";
        public const string Eliminar = "Servicios.Eliminar";
        public const string ConfigurarManoObra = "Servicios.ConfigurarManoObra";
    }

    public static class Recetas
    {
        public const string Administrar = "Recetas.Administrar";
    }

    /// <summary>Padrón de clientes (Ventas · Clientes).</summary>
    public static class Clientes
    {
        public const string LimiteCredito = "Clientes.LimiteCredito";
        public const string Crear = "Clientes.Crear";
        public const string Editar = "Clientes.Editar";
        public const string Eliminar = "Clientes.Eliminar";
    }

    /// <summary>
    /// Documentos fiscales de venta (Ventas · Registro). No hay "Editar", "Eliminar" ni
    /// "Anular": un documento fiscal es inalterable y se corrige con una nota.
    /// </summary>
    public static class Ventas
    {
        /// <summary>Emitir facturas.</summary>
        public const string Crear = "Ventas.Crear";

        /// <summary>Emitir una factura cuyo saldo queda pendiente de cobro.</summary>
        public const string VenderACredito = "Ventas.VenderACredito";

        public const string NotaCredito = "Ventas.NotaCredito";
        public const string Reembolsar = "Ventas.Reembolsar";
        public const string ConciliarCashea = "Ventas.ConciliarCashea";
        public const string NotaDebito = "Ventas.NotaDebito";

        /// <summary>Registrar documentos en papel de contingencia y transmitirlos después.</summary>
        public const string Contingencia = "Ventas.Contingencia";

        /// <summary>Cierre Z de la máquina fiscal (pone a cero sus acumulados del día).</summary>
        public const string CierreZ = "Ventas.CierreZ";

        /// <summary>Registrar comprobantes de retención de IVA de clientes agentes de retención.</summary>
        public const string Retenciones = "Ventas.Retenciones";

        /// <summary>
        /// Ver los documentos, el resumen diario y los turnos de TODAS las cajas. Sin él (el
        /// Cajero) solo se ve lo de la caja propia.
        /// </summary>
        public const string VerTodasLasCajas = "Ventas.VerTodasLasCajas";
    }

    /// <summary>
    /// Turnos de caja: abrirlo con un fondo y cerrarlo con el arqueo. Para facturar hace falta
    /// un turno abierto propio (ver <c>TurnosService</c>).
    /// </summary>
    public static class Turnos
    {
        public const string Abrir = "Turnos.Abrir";
        public const string Cerrar = "Turnos.Cerrar";

        /// <summary>Cerrar el turno de OTRO cajero (se fue sin cerrarlo). Supervisión.</summary>
        public const string CerrarAjeno = "Turnos.CerrarAjeno";
    }

    /// <summary>
    /// Padrón de cajas (Administración · Cajas). No hay "Eliminar": una caja con historia se
    /// desactiva, porque ventas, turnos y cierres Z la referencian.
    /// </summary>
    public static class Cajas
    {
        public const string Crear = "Cajas.Crear";
        public const string Editar = "Cajas.Editar";
    }

    /// <summary>
    /// Entradas al almacén. No hay "Editar" ni "Eliminar": una entrada es un documento, y un
    /// documento no se corrige ni se borra, se anula (ver <c>EntradasInventarioService</c>).
    /// </summary>
    public static class EntradasInventario
    {
        public const string Crear = "EntradasInventario.Crear";
        public const string Anular = "EntradasInventario.Anular";
    }

    /// <summary>Boletos de salida del almacén. Mismo criterio que las entradas.</summary>
    public static class SalidasInventario
    {
        public const string Crear = "SalidasInventario.Crear";
        public const string Anular = "SalidasInventario.Anular";
    }

    public static class Peticiones
    {
        public const string Solicitar = "Peticiones.Solicitar";
        public const string Resolver = "Peticiones.Resolver";
    }

    /// <summary>
    /// Los datos de la propia organización (nombre y código interno). No hay padrón ni alta:
    /// la organización nace en el primer arranque y aquí solo se corrigen sus datos.
    /// </summary>
    public static class Organizacion
    {
        public const string Editar = "Organizacion.Editar";
    }

    /// <summary>
    /// La bitácora de auditoría (Administración · Bitácora): quién cambió qué. Solo lectura; por
    /// defecto solo la ve el administrador, que recibe todos los permisos.
    /// </summary>
    /// <summary>
    /// Talonarios de formatos de contingencia (Administración · Contingencia): registrar los
    /// rangos que autorizó la imprenta. No hay "Eliminar": un rango con uso se desactiva.
    /// </summary>
    public static class RangosContingencia
    {
        public const string Crear = "RangosContingencia.Crear";
        public const string Editar = "RangosContingencia.Editar";
    }

    public static class Bitacora
    {
        public const string Ver = "Bitacora.Ver";
    }

    /// <summary>
    /// Administración · Respaldos: ver el historial y respaldar a mano. El automático del inicio
    /// de sesión no pide permiso (lo dispara cualquier usuario, sin que se entere).
    /// </summary>
    public static class Respaldos
    {
        public const string Ejecutar = "Respaldos.Ejecutar";
    }

    public static class Usuarios
    {
        public const string Crear = "Usuarios.Crear";
        public const string Editar = "Usuarios.Editar";
        public const string Eliminar = "Usuarios.Eliminar";

        /// <summary>
        /// Repartir el rol Desarrollador, que es el que lo puede todo. Va aparte de
        /// <see cref="Crear"/> para que un administrador de organización no se fabrique un
        /// usuario con más alcance del que él mismo tiene.
        /// </summary>
        public const string CrearDesarrollador = "Usuarios.CrearDesarrollador";
    }
}
