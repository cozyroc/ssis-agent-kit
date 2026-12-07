# Nightly - requirements

Build an SSIS project named **Nightly** for **SQL Server 2025 (SSIS 17)**, project deployment model, with one package,
**`Nightly.dtsx`**, that runs four steps and, when a step fails, can be restarted from that step. No Script Task or
Script Component.

## Environment

- SQL Server on `localhost`, Windows authentication.
- Your warehouse database (named in your prompt) already has these tables and this procedure. Do not change them:

  | Object | Columns / behaviour |
  |---|---|
  | `src.Orders` | `OrderID int PK, Customer nvarchar(40), Amount decimal(12,2)` - the source |
  | `stage.Orders` | same columns - staging |
  | `dw.Orders` | same columns plus `RunTag varchar(20)` |
  | `etl.StepLog` | `LogID int IDENTITY PK, RunTag varchar(20), Step varchar(20), LoggedAt datetime2 DEFAULT` |
  | `etl.Switch` | `Name varchar(20) PK, FailNow bit` - operators set `FailNow = 1` on the `Publish` row to make publishing fail |
  | `etl.usp_Publish @RunTag varchar(20)` | Fails (error 50001) when the `Publish` switch is on. Otherwise replaces `dw.Orders` with `stage.Orders` tagged with `@RunTag`, and logs the `Publish` step itself. |

- Nothing else in the database may change.

## Project

Project parameters (String):

- `RunTag`: identifies a run, for example `R1`.
- `NotifyScript`: full path of a Windows batch file (`.cmd`) that notifies the operators.
- `CheckpointFolder`: an existing folder for the package's restart information.

## Nightly.dtsx

Four steps, in this order. Each runs only if the one before succeeded.

1. **Extract**: replace the contents of `stage.Orders` with `src.Orders` using a Data Flow, then insert an `etl.StepLog`
   row (`RunTag`, `'Extract'`).
2. **Notify**: run `NotifyScript` with an **Execute Process Task**, with the `RunTag` value as its only argument.
3. **Publish**: execute `etl.usp_Publish` with the `RunTag`.
4. **Finish**: insert an `etl.StepLog` row (`RunTag`, `'Finish'`).

**Restart**: use SSIS **checkpoints**, with the checkpoint file in `CheckpointFolder`. When a run fails, running the package
again with the same parameter values continues from the step that failed: steps that completed in the failed run are
not run again (no second Extract, no second notification). A run that succeeds leaves no checkpoint file behind, so the
next run starts from step 1.

## Acceptance test

Done when this passes (ALL PASSED), with a `.dtproj` for the project:

    python -I -X utf8 acceptance.py --ispac <your .ispac> --dtproj <your .dtproj> --warehouse <your warehouse> --work-folder <a folder>

It writes its own `notify.cmd` to the work folder (it appends its argument to `notify.log` next to it), resets the
tables, and runs the package four times with the parameters set on the command line: a normal run; a run that fails at
Publish because the switch is on; the same run again after the switch is turned off, which must continue from Publish;
and a new normal run. The source changes between runs. After each run it checks `etl.StepLog`, `notify.log`,
`dw.Orders` and whether a checkpoint file is left in `CheckpointFolder`.
