// Modified 2026-12-07 for the Reasoned Access edition. GPL-3.0; see LICENSE.
namespace SinclairCC.MakeMeAdmin
{
    using System;
    using System.ServiceModel;

    /// <summary>Short-lived authenticated channels with bounded waits and fault cleanup.</summary>
    public static class AdminServiceClient
    {
        public static T Local<T>(Func<IAdminGroup, T> operation)
        {
            NetNamedPipeBinding binding = new NetNamedPipeBinding(NetNamedPipeSecurityMode.Transport);
            binding.OpenTimeout = binding.SendTimeout = binding.CloseTimeout = TimeSpan.FromSeconds(4);
            return Call(new ChannelFactory<IAdminGroup>(binding, Settings.NamedPipeServiceBaseAddress), operation);
        }

        public static T Remote<T>(string address, Func<IAdminGroup, T> operation)
        {
            NetTcpBinding binding = new NetTcpBinding(SecurityMode.Transport);
            binding.OpenTimeout = binding.SendTimeout = binding.CloseTimeout = TimeSpan.FromSeconds(10);
            return Call(new ChannelFactory<IAdminGroup>(binding, address), operation);
        }

        private static T Call<T>(ChannelFactory<IAdminGroup> factory, Func<IAdminGroup, T> operation)
        {
            IClientChannel channel = null;
            try
            {
                IAdminGroup proxy = factory.CreateChannel();
                channel = (IClientChannel)proxy;
                T result = operation(proxy);
                // A close error must not turn a completed privilege operation into a reported failure.
                try { channel.Close(); } catch (CommunicationException) { channel.Abort(); } catch (TimeoutException) { channel.Abort(); }
                try { factory.Close(); } catch (CommunicationException) { factory.Abort(); } catch (TimeoutException) { factory.Abort(); }
                return result;
            }
            catch
            {
                if (channel != null) channel.Abort();
                factory.Abort();
                throw;
            }
        }
    }
}
