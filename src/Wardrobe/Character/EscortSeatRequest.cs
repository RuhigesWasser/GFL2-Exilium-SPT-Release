namespace Gfl2.Destroyer;

internal struct EscortSeatRequest
{
	internal readonly string Id;

	internal readonly int ServiceSeat;

	internal EscortSeatRequest(string id, int seat)
	{
		Id = id;
		ServiceSeat = seat;
	}
}
