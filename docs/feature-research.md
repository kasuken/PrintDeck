# Feature research

PrintDeck borrows workflow ideas, not code or branding, from:

| Source | Useful idea | PrintDeck's implementation |
|---|---|---|
| [Spoolman](https://github.com/Donkie/Spoolman) | Per-spool inventory and remaining-weight tracking | Local spool library, material/location search and low-stock thresholds |
| [SimplyPrint](https://simplyprint.io/features) | Queues, filament management and searchable history | Ordered manual plans and immutable completed/failed results |
| [Reddit: inventory management](https://www.reddit.com/r/prusa3d/comments/rjuvho/simple_inventory_management_software/) | Material metadata, consumable thresholds and costs | Spool details, storage locations and material-cost estimates |
| [Reddit: BambuLab cost estimator](https://www.reddit.com/r/BambuLab/comments/1cvdstj/3d_printing_cost_estimator/) | Understanding material and electricity costs | Per-plan estimates and recorded actual costs |
| [Reddit: 3D Print Log maintenance announcement](https://www.reddit.com/r/3Dprinting/comments/123kvw5/3d_print_log_now_has_printer_maintenance_tracking/) | Keeping a record of nozzle changes and maintenance | Recurring reminders based on logged print hours |

The maintenance thread is a product announcement, not independent demand
evidence. Reddit findings came from search-index excerpts because direct thread
retrieval was blocked. These are anecdotal inputs, not a representative survey.

The deliberate boundary is local, manual operation: no cloud account, automatic
printer dispatch, cloud sync, slicer replacement or automatic stock deduction
from telemetry. Actual usage is recorded by the operator, including failed prints.

## Telemetry interpretation

The printer dashboard uses conservative mappings cross-checked against the public
[ha-bambulab integration](https://github.com/greghesp/ha-bambulab) at revision
`ea60d95c4b66cecd22b7ce81e4d910671113c6b8`:

- [Fan channels](https://github.com/greghesp/ha-bambulab/blob/ea60d95c4b66cecd22b7ce81e4d910671113c6b8/custom_components/bambu_lab/pybambu/models.py#L925-L937):
  `big_fan1_speed` is auxiliary and `big_fan2_speed` is chamber.
- [External feed and no-tray states](https://github.com/greghesp/ha-bambulab/blob/ea60d95c4b66cecd22b7ce81e4d910671113c6b8/tests/pybambu/test_in_extruder.py#L279-L293):
  tray 254 is external; tray 255 must not select the external spool by default.
- [Chamber capability](https://github.com/greghesp/ha-bambulab/blob/ea60d95c4b66cecd22b7ce81e4d910671113c6b8/custom_components/bambu_lab/definitions.py#L378-L398):
  a reported field is not proof that every model has the corresponding sensor.

Reference behavior informed the mappings; no implementation was copied.
Unknown stages, status codes, bitfields and time counters remain available in the
report explorer without guessed meanings. The bundled report is synthetic and
contains no customer filenames, credentials or network identifiers.
