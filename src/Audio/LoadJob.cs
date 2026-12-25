using System;
using System.Threading;

namespace Gfl2.ElmoAudio;

internal sealed class LoadJob
{
	internal readonly Asset Item;

	internal volatile bool Done;

	internal Packets Packets;

	internal string Error;

	internal LoadJob(Asset item)
	{
		LoadJob loadJob = this;
		Item = item;
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				loadJob.Packets = new Packets(item);
			}
			catch (Exception ex)
			{
				loadJob.Error = ex.Message;
			}
			finally
			{
				loadJob.Done = true;
			}
		});
	}
}
