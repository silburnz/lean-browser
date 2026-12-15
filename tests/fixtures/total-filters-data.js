/* Exact filter-bar transcripts and option catalogues for Total Filters mocks. StandingInRed Studios. */
(function (root) {
  var CONTRACTS = [
    'CPM Repairs LBS', 'ASC Repairs', 'CPM Voids', 'CPM Rechargeable', 'External Repairs',
    'Markets Repairs', 'Parks and Countryside Repairs', 'Housing Repairs', 'CAMS Repairs',
    'Facilities Management Repair', 'Catering Repairs', 'Cleaning Repairs', 'Catering Rechargeable',
    'Schools Repairs', 'Housing Commercial Gas', 'Small Quoted Works', 'ASC Minor Works',
    'Housing Communal Electrical',
    'Housing Cyclical Remedial', 'Housing Cyclical',
    'Dummy Other Contract',
  ];
  var WORK_STREAMS = ['Responsive Electrical', 'Cyclical - MVHR', 'Gas Servicing'];
  var STATUSES = ['New', 'Open', 'Allocated', 'All'];
  var TEAMS = [
    'CPM MO Pending',
    'Auto Gates Intruder CCTV (Mick Burke)',
    'Air Conditioning Refrigeration Ventilation (John Flinn)',
    'Electrical Periodic Housing (Stuart Newton)',
    'Electrical Periodic Non-Housing (Not In Use)',
    'Electrical Periodic Non-Housing (Gurdial Sor)',
    'Gas Servicing Biomass (Dave Burton)',
    'Responsive Electricians (Ian Johnson)',
  ];
  var FILTERS = {
    responsiveElectrical: {
      displayName: 'Responsive Electrical Work',
      text: 'Contract : CPM Repairs LBS, ASC Repairs, CPM Voids, CPM Rechargeable, External Repairs, Markets Repairs, Parks and Countryside Repairs, Housing Repairs, CAMS Repairs, Facilities Management Repair, Catering Repairs, Cleaning Repairs, Catering Rechargeable, Schools Repairs, Housing Commercial Gas, Small Quoted Works, ASC Minor Works, Housing Communal Electrical | Work stream : Responsive Electrical | Order status : New | Team : Not CPM MO Pending, Not Auto Gates Intruder CCTV (Mick Burke), Not Air Conditioning Refrigeration Ventilation (John Flinn), Not Electrical Periodic Housing (Stuart Newton), Not Electrical Periodic Non-Housing (Not In Use), Not Electrical Periodic Non-Housing (Gurdial Sor), Not Gas Servicing Biomass (Dave Burton)',
    },
    mvhrServicing: {
      displayName: 'MVHR Servicing',
      text: 'Contract : Housing Cyclical Remedial, Housing Cyclical | Work stream : Cyclical - MVHR | Order status : New',
    },
  };
  var api = { FILTERS: FILTERS, CONTRACTS: CONTRACTS, WORK_STREAMS: WORK_STREAMS, STATUSES: STATUSES, TEAMS: TEAMS };
  root.TF_MOCK = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
