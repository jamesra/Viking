using AnnotationVizLib.WCFClient.AnnotationClient;
using System.Diagnostics;

namespace AnnotationVizLib.WCFClient
{
    public static class ConnectionFactory
    {
        public static string Endpoint
        {
            get
            {
                System.Diagnostics.Debug.Assert(_Endpoint != null, "AnnotationGraphLib.ConnectionFactory used before SetConnection(endpoint, userCredentials) was called");

                return _Endpoint;
            }
        }
        private static string _Endpoint = null;

        public static System.Net.NetworkCredential UserCredentials
        {
            get
            {
                System.Diagnostics.Debug.Assert(_userCredentials != null, "AnnotationGraphLib.ConnectionFactory used before SetConnection(endpoint, userCredentials) was called");

                return _userCredentials;
            }
        }
        private static System.Net.NetworkCredential _userCredentials = null;

        public static void SetConnection(string endpoint, System.Net.NetworkCredential userCredentials)
        {
            ConnectionFactory._Endpoint = endpoint;
            ConnectionFactory._userCredentials = userCredentials;
        }

        public static AnnotateStructureTypesClient CreateStructureTypesClient()
        {
            Debug.Assert(_Endpoint != null, "SetConnection(endpoint, userCredentials) has not been called");
            AnnotateStructureTypesClient proxy = new();
            proxy.Endpoint.Address = new System.ServiceModel.EndpointAddress(ConnectionFactory.Endpoint);
            proxy.ClientCredentials.UserName.UserName = ConnectionFactory.UserCredentials.UserName;
            proxy.ClientCredentials.UserName.Password = ConnectionFactory.UserCredentials.Password;
            return proxy;
        }

        public static AnnotateStructuresClient CreateStructuresClient()
        {
            Debug.Assert(_Endpoint != null, "SetConnection(endpoint, userCredentials) has not been called");
            AnnotateStructuresClient proxy = new();
            proxy.Endpoint.Address = new System.ServiceModel.EndpointAddress(ConnectionFactory.Endpoint);
            proxy.ClientCredentials.UserName.UserName = ConnectionFactory.UserCredentials.UserName;
            proxy.ClientCredentials.UserName.Password = ConnectionFactory.UserCredentials.Password;
            return proxy;
        }

        public static AnnotateLocationsClient CreateLocationsClient()
        {
            Debug.Assert(_Endpoint != null, "SetConnection(endpoint, userCredentials) has not been called");
            AnnotateLocationsClient proxy = new();
            proxy.Endpoint.Address = new System.ServiceModel.EndpointAddress(ConnectionFactory.Endpoint);
            proxy.ClientCredentials.UserName.UserName = ConnectionFactory.UserCredentials.UserName;
            proxy.ClientCredentials.UserName.Password = ConnectionFactory.UserCredentials.Password;
            return proxy;
        }

        public static VolumeMetaClient CreateVolumeMetaClient()
        {
            Debug.Assert(_Endpoint != null, "SetConnection(endpoint, userCredentials) has not been called");
            VolumeMetaClient proxy = new();
            proxy.Endpoint.Address = new System.ServiceModel.EndpointAddress(ConnectionFactory.Endpoint);
            proxy.ClientCredentials.UserName.UserName = ConnectionFactory.UserCredentials.UserName;
            proxy.ClientCredentials.UserName.Password = ConnectionFactory.UserCredentials.Password;
            return proxy;
        }

        // No ServerCertificateValidationCallback: the normal Windows certificate checks apply (review q001010, James,
        // 2026-12-07). It used to accept every certificate, process-wide, for any tool using this library.
    }
}
