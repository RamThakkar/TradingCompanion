using AutoMapper;
using TradingCompanion.Application.DTOs;
using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Application.Mappings;

/// <summary>
/// AutoMapper profile for all trading-related entity → DTO mappings.
/// Add new CreateMap calls here as new DTOs are created.
/// </summary>
public class TradingMappingProfile : Profile
{
    public TradingMappingProfile()
    {
        // ===== Symbol =====
        CreateMap<Symbol, SymbolDto>()
            .ForMember(d => d.Type, opt => opt.MapFrom(s => s.Type.ToString()));

        // ===== Candle =====
        CreateMap<Candle, CandleDto>()
            .ForMember(d => d.TimeFrame, opt => opt.MapFrom(s => s.TimeFrame.ToString()));

        // ===== DailyData =====
        CreateMap<DailyData, DailyDataDto>()
            .ForMember(d => d.Symbol, opt => opt.MapFrom(s => s.Symbol != null ? s.Symbol.Code : string.Empty));

        // ===== Signal =====
        CreateMap<Signal, SignalDto>()
            .ForMember(d => d.Symbol, opt => opt.MapFrom(s => s.Symbol != null ? s.Symbol.Code : string.Empty))
            .ForMember(d => d.Setup, opt => opt.MapFrom(s => s.Setup.ToString()))
            .ForMember(d => d.SignalType, opt => opt.MapFrom(s => s.SignalType.ToString()));

        // ===== TradeJournal =====
        CreateMap<TradeJournal, TradeDto>()
            .ForMember(d => d.Symbol, opt => opt.MapFrom(s => s.Symbol != null ? s.Symbol.Code : string.Empty))
            .ForMember(d => d.Status, opt => opt.MapFrom(s => s.Status.ToString()));
    }
}
