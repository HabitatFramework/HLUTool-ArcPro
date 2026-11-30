// HLUTool is used to view and maintain habitat and land use GIS data.
// Copyright © 2011 Hampshire Biodiversity Information Centre
// Copyright © 2019 Greenspace Information for Greater London CIC
// Copyright © 2025-2026 Andy Foy Consulting
//
// This file is part of HLUTool.
//
// HLUTool is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// HLUTool is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with HLUTool.  If not, see <http://www.gnu.org/licenses/>.

using HLU.Data.Connection;
using HLU.Exceptions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;

namespace HLU.Data.Model
{
    /// <summary>
    /// Provides a generic data adapter for performing fill, update, insert, and delete operations on a strongly typed
    /// DataTable and its associated DataRow type.
    /// </summary>
    /// <remarks>This adapter enables data binding and CRUD operations for custom DataTable and DataRow types,
    /// supporting advanced filtering and transactional updates. It is intended for use with strongly typed datasets and
    /// provides integration with data-binding frameworks. The adapter manages command and connection objects internally
    /// and supports batch operations. Thread safety is not guaranteed; use separate instances for concurrent
    /// operations.</remarks>
    /// <typeparam name="T">The type of DataTable to be managed by the adapter. Must be a subclass of DataTable with a parameterless
    /// constructor.</typeparam>
    /// <typeparam name="R">The type of DataRow contained in the DataTable. Must match the row type of T.</typeparam>
    public partial class HluTableAdapter<T, R> : Component
        where T : DataTable, new()
        where R : DataRow
    {
        #region Fields

        private IDbDataAdapter _adapter;

        private IDbCommand[] _commandCollection;

        private bool _clearBeforeFill;

        private DbBase _db;

        private T _hluTable;

        private int _columnCount;

        private string _originalSelectCommand;

        private Dictionary<string, Type> _columnsDic;

        private Dictionary<string, int> _paramsDelOrig;

        private Dictionary<string, int> _paramsUpdCurr;

        private Dictionary<string, int> _paramsUpdOrig;

        #endregion Fields

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the HluTableAdapter class using the specified database connection.
        /// </summary>
        /// <remarks>The type parameter R must match the row type of T. If this condition is not met, an
        /// ArgumentException is thrown during construction.</remarks>
        /// <param name="db">The database connection to be used by the adapter. Cannot be null.</param>
        internal HluTableAdapter(DbBase db)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(db);

                if (typeof(T).GetProperty("Item").PropertyType != typeof(R))
                    throw new ArgumentException("Type parameter R must be the row type of T.");

                var columns = typeof(T).GetProperties().Where(pi => pi.PropertyType == typeof(DataColumn));
                _columnsDic = columns.ToDictionary(pi => pi.Name, pi => pi.PropertyType);

                _db = db;
                ClearBeforeFill = true;
            }
            catch { throw; }
        }

        #endregion Constructor

        #region Properties

        /// <summary>
        /// Gets the underlying data adapter used for database operations.
        /// </summary>
        /// <value>
        /// The data adapter instance. This property is lazily initialized and will be created on
        /// first access if it has not already been set.
        /// </value>
        protected internal IDbDataAdapter Adapter
        {
            get
            {
                if (_adapter == null)
                    InitAdapter();
                return _adapter;
            }
        }

        /// <summary>
        /// Gets the database connection used by the adapter.
        /// </summary>
        /// <value>The database connection instance.</value>
        internal IDbConnection Connection
        {
            get
            {
                return _db.Connection;
            }
        }

        /// <summary>
        /// Gets the database transaction used by the adapter.
        /// </summary>
        /// <value>The database transaction instance, or null if no transaction is currently active.</value>
        internal IDbTransaction Transaction
        {
            get
            {
                return _db.Transaction;
            }
        }

        /// <summary>
        /// Gets the collection of commands used by the adapter.
        /// </summary>
        /// <value>
        /// An array of database commands. This collection is lazily initialized and will be created
        /// on first access if it has not already been set.
        /// </value>
        protected IDbCommand[] CommandCollection
        {
            get
            {
                if (_commandCollection == null)
                    InitCommandCollection();
                return _commandCollection;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether existing rows should be cleared before new data is loaded.
        /// </summary>
        /// <remarks>Set this property to <see langword="true"/> to remove all existing rows from the
        /// target data table before filling it with new data. If set to <see langword="false"/>, new data will be
        /// appended to the existing rows.</remarks>
        /// <value><c>true</c> if existing rows should be cleared before filling; otherwise, <c>false</c>.</value>
        public bool ClearBeforeFill
        {
            get
            {
                return _clearBeforeFill;
            }
            set
            {
                _clearBeforeFill = value;
            }
        }

        /// <summary>
        /// Initializes the data adapter and its associated commands for the specified DataTable type.
        /// </summary>
        /// <exception cref="Exception"></exception>
        private void InitAdapter()
        {
            // Initialize the strongly typed DataTable if it hasn't been created yet
            if (_hluTable == null)
            {
                _hluTable = new T();
                _columnCount = _hluTable.Columns.Count;
            }

            // Create the data adapter for the specified DataTable
            IDbDataAdapter adapter = _db.CreateAdapter(_hluTable);

            // Ensure the table has a primary key defined
            if (adapter == null)
                throw new KeyNotFoundException($"Table '{_hluTable.TableName}' has no primary key.");

            // Store original select command and parameter mappings for later use
            string originalSelectCommand = adapter.SelectCommand.CommandText;

            Dictionary<string, int> paramsDelOrig = (from DbParameter p in adapter.DeleteCommand.Parameters
                                                     where p.Direction == ParameterDirection.Input &&
                                                     p.SourceVersion == DataRowVersion.Original && !p.SourceColumnNullMapping
                                                     select new
                                                     {
                                                         key = p.SourceColumn,
                                                         value = adapter.DeleteCommand.Parameters.IndexOf(p)
                                                     }
                              ).ToDictionary(kv => kv.key, kv => kv.value);

            Dictionary<string, int> paramsUpdCurr = [];
            Dictionary<string, int> paramsUpdOrig = [];

            for (int i = 0; i < adapter.UpdateCommand.Parameters.Count; i++)
            {
                DbParameter p = (DbParameter)adapter.UpdateCommand.Parameters[i];
                if (p.Direction != ParameterDirection.Input)
                    continue;
                switch (p.SourceVersion)
                {
                    case DataRowVersion.Current:
                        if (!string.IsNullOrEmpty(p.SourceColumn))
                            paramsUpdCurr.Add(p.SourceColumn, i);
                        break;

                    case DataRowVersion.Original:
                        if (!p.SourceColumnNullMapping)
                            paramsUpdOrig.Add(p.SourceColumn, i);
                        break;
                }
            }

            // Commit all state atomically only after all initialization succeeds
            _adapter = adapter;
            _originalSelectCommand = originalSelectCommand;
            _paramsDelOrig = paramsDelOrig;
            _paramsUpdCurr = paramsUpdCurr;
            _paramsUpdOrig = paramsUpdOrig;
        }

        /// <summary>
        /// Initializes the collection of database commands used by the data adapter.
        /// </summary>
        /// <remarks>This method prepares the command collection for executing database operations,
        /// typically by configuring the primary select command. It should be called before attempting to access or
        /// execute commands from the collection.</remarks>
        private void InitCommandCollection()
        {
            if (_adapter == null || _adapter.SelectCommand == null)
                InitAdapter();
            IDbCommand[] commandCollection = [_db.CreateCommand()];
            commandCollection[0].Connection = Connection;
            commandCollection[0].CommandText = _adapter.SelectCommand.CommandText;
            commandCollection[0].CommandType = CommandType.Text;
            if (_db.Transaction != null)
                commandCollection[0].Transaction = _db.Transaction;
            _commandCollection = commandCollection;
        }

        /// <summary>
        /// Fills the specified data table with data from the database.
        /// </summary>
        /// <param name="dataTable">The data table to fill. If null, a new instance will be created.</param>
        /// <returns>The number of rows added to or refreshed in the data table.</returns>
        [DataObjectMethod(DataObjectMethodType.Fill, true)]
        public virtual int Fill(T dataTable)
        {
            dataTable ??= new T();
            Adapter.SelectCommand = CommandCollection[0];
            if (ClearBeforeFill == true)
                dataTable.Clear();
            int returnValue = _db.FillTable(Adapter.SelectCommand.CommandText, ref dataTable);
            return returnValue;
        }

        /// <summary>
        /// Fills the specified data table with data from the database using a custom WHERE clause.
        /// </summary>
        /// <param name="dataTable">The data table to fill. If null, a new instance will be created.</param>
        /// <param name="whereClause">The custom WHERE clause to apply to the query.</param>
        /// <returns>The number of rows added to or refreshed in the data table.</returns>
        public virtual int Fill(T dataTable, string whereClause)
        {
            if (!string.IsNullOrEmpty(whereClause))
            {
                dataTable ??= new T();
                CommandCollection[0].CommandText = _originalSelectCommand +
                    (!whereClause.TrimStart().StartsWith("WHERE", StringComparison.CurrentCultureIgnoreCase) ? " WHERE " : "") + whereClause;
                return Fill(dataTable);
            }
            return -1;
        }

        /// <summary>
        /// Fills the specified data table with data from the database using a list of filter conditions for the WHERE clause.
        /// </summary>
        /// <param name="dataTable">The data table to fill. If null, a new instance will be created.</param>
        /// <param name="whereClause">A list of filter conditions to apply to the WHERE clause.</param>
        /// <returns>The number of rows added to or refreshed in the data table.</returns>
        public virtual int Fill(T dataTable, List<SqlFilterCondition> whereClause)
        {
            if (whereClause == null || whereClause.Count == 0)
                return Fill(dataTable);

            try
            {
                if (dataTable == null)
                    dataTable = new T();
                else if (ClearBeforeFill == true)
                    dataTable.Clear();

                CommandCollection[0].CommandText = _originalSelectCommand +
                    _db.WhereClause(true, true, true, whereClause);

                return Fill(dataTable);
            }
            catch { return -1; }
        }

        /// <summary>
        /// Fills the specified data table with data from the database using multiple sets of filter conditions for the WHERE clause.
        /// </summary>
        /// <param name="dataTable">The data table to fill. If null, a new instance will be created.</param>
        /// <param name="whereClause">A list of lists of filter conditions to apply to the WHERE clause.</param>
        /// <returns>The number of rows added to or refreshed in the data table.</returns>
        public virtual int Fill(T dataTable, List<List<SqlFilterCondition>> whereClause)
        {
            if (whereClause == null || whereClause.Count == 0)
                return Fill(dataTable);

            try
            {
                if (dataTable == null)
                    dataTable = new T();
                else if (ClearBeforeFill == true)
                    dataTable.Clear();

                bool backupClearBeforeFill = ClearBeforeFill;
                ClearBeforeFill = false;

                foreach (List<SqlFilterCondition> oneWhereClause in whereClause)
                {
                    CommandCollection[0].CommandText = _originalSelectCommand +
                        _db.WhereClause(true, true, true, oneWhereClause);
                    Fill(dataTable);
                }

                ClearBeforeFill = backupClearBeforeFill;

                return dataTable.Rows.Count;
            }
            catch { return -1; }
        }

        /// <summary>
        /// Retrieves all data from the database into a new instance of the DataTable.
        /// </summary>
        /// <returns></returns>
        [DataObjectMethod(DataObjectMethodType.Select, true)]
        public virtual T GetData()
        {
            Adapter.SelectCommand = CommandCollection[0];
            _db.FillTable(ref _hluTable);
            return _hluTable;
        }

        /// <summary>
        /// Updates the database with changes made to the specified data table.
        /// </summary>
        /// <param name="dataTable">The data table to update.</param>
        /// <returns>The number of rows affected.</returns>
        public virtual int Update(T dataTable)
        {
            return _db.Update(dataTable);
        }

        /// <summary>
        /// Updates the database with changes made to the specified dataset.
        /// </summary>
        /// <param name="dataSet">The dataset to update.</param>
        /// <returns>The number of rows affected.</returns>
        public virtual int Update(HluDataSet dataSet)
        {
            return Adapter.Update(dataSet);
        }

        /// <summary>
        /// Updates the database with changes made to the specified data row.
        /// </summary>
        /// <param name="dataRow">The data row to update.</param>
        /// <returns>The number of rows affected.</returns>
        public virtual int Update(R dataRow)
        {
            return _db.Update<T, R>([dataRow]);
        }

        /// <summary>
        /// Updates the database with changes made to the specified array of data rows.
        /// </summary>
        /// <param name="dataRows">The array of data rows to update.</param>
        /// <returns>The number of rows affected.</returns>
        public virtual int Update(R[] dataRows)
        {
            return _db.Update<T, R>(dataRows);
        }

        /// <summary>
        /// Deletes the specified original data row from the database.
        /// </summary>
        /// <param name="originalRow">The original data row to delete.</param>
        /// <returns>The number of rows affected.</returns>
        [DataObjectMethod(DataObjectMethodType.Delete, true)]
        public virtual int Delete(R originalRow)
        {
            ConnectionState previousConnectionState = Adapter.UpdateCommand.Connection.State;

            try
            {
                // on any error the entire operation should fail, so we don't check whether parameters are found
                foreach (KeyValuePair<string, Type> kv in _columnsDic)
                {
                    DataColumn col =
                        (DataColumn)originalRow.Table.GetType().GetProperty(kv.Key).GetValue(originalRow.Table, null);

                    ((IDataParameter)Adapter.DeleteCommand.Parameters[
                        _paramsDelOrig.Single(p => p.Key == col.ColumnName).Value]).Value =
                        originalRow.IsNull(col) ? DBNull.Value : originalRow[col];
                }

                if ((Adapter.DeleteCommand.Connection.State & ConnectionState.Open) != ConnectionState.Open)
                    Adapter.DeleteCommand.Connection.Open();

                if (_db.Transaction != null)
                    Adapter.DeleteCommand.Transaction = _db.Transaction;

                int returnValue = Adapter.DeleteCommand.ExecuteNonQuery();

                return returnValue;
            }
            finally
            {
                if (previousConnectionState == ConnectionState.Closed)
                    Adapter.DeleteCommand.Connection.Close();
            }
        }

        /// <summary>
        /// Inserts the specified data row into the database.
        /// </summary>
        /// <param name="row">The data row to insert.</param>
        /// <returns>The number of rows affected.</returns>
        [DataObjectMethod(DataObjectMethodType.Insert, true)]
        public virtual int Insert(R row)
        {
            ConnectionState previousConnectionState = Adapter.InsertCommand.Connection.State;

            try
            {
                for (int i = 0; i < _columnCount; i++)
                    ((IDataParameter)Adapter.InsertCommand.Parameters[i]).Value =
                        row.IsNull(row.Table.Columns[i]) ? DBNull.Value : row[i];

                if ((Adapter.InsertCommand.Connection.State & ConnectionState.Open) != ConnectionState.Open)
                    Adapter.InsertCommand.Connection.Open();

                if (_db.Transaction != null)
                    Adapter.InsertCommand.Transaction = _db.Transaction;

                int returnValue = Adapter.InsertCommand.ExecuteNonQuery();

                return returnValue;
            }
            finally
            {
                if (previousConnectionState == ConnectionState.Closed)
                    Adapter.InsertCommand.Connection.Close();
            }
        }

        /// <summary>
        /// Updates the specified data row in the database using the original row for concurrency checks.
        /// </summary>
        /// <param name="newRow">The new data row with updated values.</param>
        /// <param name="originalRow">The original data row for concurrency checks.</param>
        /// <returns>The number of rows affected.</returns>
        [DataObjectMethod(DataObjectMethodType.Update, true)]
        public virtual int Update(R newRow, R originalRow)
        {
            ConnectionState previousConnectionState = Adapter.UpdateCommand.Connection.State;

            try
            {
                // on any error the entire operation should fail, so we don't check whether parameters are found
                foreach (KeyValuePair<string, Type> kv in _columnsDic)
                {
                    DataColumn col =
                        (DataColumn)originalRow.Table.GetType().GetProperty(kv.Key).GetValue(originalRow.Table, null);

                    ((IDataParameter)Adapter.UpdateCommand.Parameters[
                        _paramsUpdOrig.Single(p => p.Key == col.ColumnName).Value]).Value =
                        originalRow.IsNull(col) ? DBNull.Value : originalRow[col];
                }

                if ((Adapter.UpdateCommand.Connection.State & ConnectionState.Open) != ConnectionState.Open)
                    Adapter.UpdateCommand.Connection.Open();

                if (_db.Transaction != null)
                    Adapter.UpdateCommand.Transaction = _db.Transaction;

                int returnValue = Adapter.UpdateCommand.ExecuteNonQuery();

                return returnValue;
            }
            finally
            {
                if (previousConnectionState == ConnectionState.Closed)
                    Adapter.UpdateCommand.Connection.Close();
            }
        }

        #endregion Properties
    }

    /// <summary>
    /// TableAdapterManager is used to coordinate TableAdapters in the dataset to enable Hierarchical Update scenarios
    ///</summary>
    [DesignerCategory("code")]
    [ToolboxItem(true)]
    public partial class TableAdapterManager : Component
    {
        #region TableAdapters

        private HluTableAdapter<HluDataSet.exportsDataTable, HluDataSet.exportsRow> _exportsTableAdapter;

        private HluTableAdapter<HluDataSet.exports_field_typesDataTable, HluDataSet.exports_field_typesRow> _exports_field_typesTableAdapter;

        private HluTableAdapter<HluDataSet.exports_fieldsDataTable, HluDataSet.exports_fieldsRow> _exports_fieldsTableAdapter;

        private HluTableAdapter<HluDataSet.historyDataTable, HluDataSet.historyRow> _historyTableAdapter;

        private HluTableAdapter<HluDataSet.incidDataTable, HluDataSet.incidRow> _incidTableAdapter;

        private HluTableAdapter<HluDataSet.incid_bapDataTable, HluDataSet.incid_bapRow> _incid_bapTableAdapter;

        private HluTableAdapter<HluDataSet.incid_conditionDataTable, HluDataSet.incid_conditionRow> _incid_conditionTableAdapter;

        private HluTableAdapter<HluDataSet.incid_secondaryDataTable, HluDataSet.incid_secondaryRow> _incid_secondaryTableAdapter;

        private HluTableAdapter<HluDataSet.incid_ihs_complexDataTable, HluDataSet.incid_ihs_complexRow> _incid_ihs_complexTableAdapter;

        private HluTableAdapter<HluDataSet.incid_ihs_formationDataTable, HluDataSet.incid_ihs_formationRow> _incid_ihs_formationTableAdapter;

        private HluTableAdapter<HluDataSet.incid_ihs_managementDataTable, HluDataSet.incid_ihs_managementRow> _incid_ihs_managementTableAdapter;

        private HluTableAdapter<HluDataSet.incid_ihs_matrixDataTable, HluDataSet.incid_ihs_matrixRow> _incid_ihs_matrixTableAdapter;

        private HluTableAdapter<HluDataSet.incid_mm_polygonsDataTable, HluDataSet.incid_mm_polygonsRow> _incid_mm_polygonsTableAdapter;

        private HluTableAdapter<HluDataSet.incid_mm_linesDataTable, HluDataSet.incid_mm_linesRow> _incid_mm_linesTableAdapter;

        private HluTableAdapter<HluDataSet.incid_mm_pointsDataTable, HluDataSet.incid_mm_pointsRow> _incid_mm_pointsTableAdapter;

        private HluTableAdapter<HluDataSet.incid_sourcesDataTable, HluDataSet.incid_sourcesRow> _incid_sourcesTableAdapter;

        private HluTableAdapter<HluDataSet.incid_osmm_updatesDataTable, HluDataSet.incid_osmm_updatesRow> _incid_osmm_updatesTableAdapter;

        private HluTableAdapter<HluDataSet.lut_conditionDataTable, HluDataSet.lut_conditionRow> _lut_conditionTableAdapter;

        private HluTableAdapter<HluDataSet.lut_condition_qualifierDataTable, HluDataSet.lut_condition_qualifierRow> _lut_condition_qualifierTableAdapter;

        private HluTableAdapter<HluDataSet.lut_primary_categoryDataTable, HluDataSet.lut_primary_categoryRow> _lut_primary_categoryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_primaryDataTable, HluDataSet.lut_primaryRow> _lut_primaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_primary_bap_habitatDataTable, HluDataSet.lut_primary_bap_habitatRow> _lut_primary_bap_habitatTableAdapter;

        private HluTableAdapter<HluDataSet.lut_secondary_groupDataTable, HluDataSet.lut_secondary_groupRow> _lut_secondary_groupTableAdapter;

        private HluTableAdapter<HluDataSet.lut_secondaryDataTable, HluDataSet.lut_secondaryRow> _lut_secondaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_secondary_bap_habitatDataTable, HluDataSet.lut_secondary_bap_habitatRow> _lut_secondary_bap_habitatTableAdapter;

        private HluTableAdapter<HluDataSet.lut_primary_secondaryDataTable, HluDataSet.lut_primary_secondaryRow> _lut_primary_secondaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_primary_secondaryDataTable, HluDataSet.lut_ihs_primary_secondaryRow> _lut_ihs_primary_secondaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_osmm_habitat_xrefDataTable, HluDataSet.lut_osmm_habitat_xrefRow> _lut_osmm_habitat_xrefTableAdapter;

        private HluTableAdapter<HluDataSet.lut_quality_determinationDataTable, HluDataSet.lut_quality_determinationRow> _lut_quality_determinationTableAdapter;

        private HluTableAdapter<HluDataSet.lut_quality_interpretationDataTable, HluDataSet.lut_quality_interpretationRow> _lut_quality_interpretationTableAdapter;

        private HluTableAdapter<HluDataSet.lut_boundary_mapDataTable, HluDataSet.lut_boundary_mapRow> _lut_boundary_mapTableAdapter;

        private HluTableAdapter<HluDataSet.lut_habitat_classDataTable, HluDataSet.lut_habitat_classRow> _lut_habitat_classTableAdapter;

        private HluTableAdapter<HluDataSet.lut_habitat_typeDataTable, HluDataSet.lut_habitat_typeRow> _lut_habitat_typeTableAdapter;

        private HluTableAdapter<HluDataSet.lut_habitat_type_primaryDataTable, HluDataSet.lut_habitat_type_primaryRow> _lut_habitat_type_primaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_habitat_type_secondaryDataTable, HluDataSet.lut_habitat_type_secondaryRow> _lut_habitat_type_secondaryTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_complexDataTable, HluDataSet.lut_ihs_complexRow> _lut_ihs_complexTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_formationDataTable, HluDataSet.lut_ihs_formationRow> _lut_ihs_formationTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_habitatDataTable, HluDataSet.lut_ihs_habitatRow> _lut_ihs_habitatTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_managementDataTable, HluDataSet.lut_ihs_managementRow> _lut_ihs_managementTableAdapter;

        private HluTableAdapter<HluDataSet.lut_ihs_matrixDataTable, HluDataSet.lut_ihs_matrixRow> _lut_ihs_matrixTableAdapter;

        private HluTableAdapter<HluDataSet.lut_importanceDataTable, HluDataSet.lut_importanceRow> _lut_importanceTableAdapter;

        private HluTableAdapter<HluDataSet.lut_last_incidDataTable, HluDataSet.lut_last_incidRow> _lut_last_incidTableAdapter;

        private HluTableAdapter<HluDataSet.lut_legacy_habitatDataTable, HluDataSet.lut_legacy_habitatRow> _lut_legacy_habitatTableAdapter;

        private HluTableAdapter<HluDataSet.lut_operationDataTable, HluDataSet.lut_operationRow> _lut_operationTableAdapter;

        private HluTableAdapter<HluDataSet.lut_processDataTable, HluDataSet.lut_processRow> _lut_processTableAdapter;

        private HluTableAdapter<HluDataSet.lut_reasonDataTable, HluDataSet.lut_reasonRow> _lut_reasonTableAdapter;

        private HluTableAdapter<HluDataSet.lut_site_idDataTable, HluDataSet.lut_site_idRow> _lut_site_idTableAdapter;

        private HluTableAdapter<HluDataSet.lut_sourcesDataTable, HluDataSet.lut_sourcesRow> _lut_sourcesTableAdapter;

        private HluTableAdapter<HluDataSet.lut_userDataTable, HluDataSet.lut_userRow> _lut_userTableAdapter;

        private HluTableAdapter<HluDataSet.lut_versionDataTable, HluDataSet.lut_versionRow> _lut_versionTableAdapter;

        private HluTableAdapter<HluDataSet.lut_osmm_updates_spatialDataTable, HluDataSet.lut_osmm_updates_spatialRow> _lut_osmm_updates_spatialTableAdapter;

        private HluTableAdapter<HluDataSet.lut_osmm_updates_processDataTable, HluDataSet.lut_osmm_updates_processRow> _lut_osmm_updates_processTableAdapter;

        private HluTableAdapter<HluDataSet.lut_osmm_updates_changeDataTable, HluDataSet.lut_osmm_updates_changeRow> _lut_osmm_updates_changeTableAdapter;

        #endregion TableAdapters

        #region Fields

        private UpdateOrderOption _updateOrder;

        private bool _backupDataSetBeforeUpdate;

        private DbBase _db;

        private Dictionary<Type, PropertyInfo> _tableAdapterMatches;

        private string _sameConnErrorMsg =
            "All TableAdapters managed by a TableAdapterManager must use the same connection string.";

        private static readonly Type[] value = [
                        typeof(HluDataSet.incidDataTable),
                typeof(HluDataSet.incid_bapDataTable),
                typeof(HluDataSet.incid_conditionDataTable),
                typeof(HluDataSet.incid_secondaryDataTable),
                typeof(HluDataSet.incid_ihs_complexDataTable),
                typeof(HluDataSet.incid_ihs_formationDataTable),
                typeof(HluDataSet.incid_ihs_managementDataTable),
                typeof(HluDataSet.incid_ihs_matrixDataTable),
                typeof(HluDataSet.incid_sourcesDataTable),
                typeof(HluDataSet.incid_osmm_updatesDataTable) ];

        private static Type[] DataTableTypes = value;

        private static readonly Type[] value1 = [
                        typeof(HluDataSet.exportsDataTable),
                typeof(HluDataSet.exports_field_typesDataTable),
                typeof(HluDataSet.exports_fieldsDataTable),
                typeof(HluDataSet.lut_quality_determinationDataTable),
                typeof(HluDataSet.lut_quality_interpretationDataTable),
                typeof(HluDataSet.lut_boundary_mapDataTable),
                typeof(HluDataSet.lut_habitat_classDataTable),
                typeof(HluDataSet.lut_habitat_typeDataTable),
                typeof(HluDataSet.lut_conditionDataTable),
                typeof(HluDataSet.lut_condition_qualifierDataTable),
                typeof(HluDataSet.lut_primary_categoryDataTable),
                typeof(HluDataSet.lut_primaryDataTable),
                typeof(HluDataSet.lut_primary_bap_habitatDataTable),
                typeof(HluDataSet.lut_secondary_groupDataTable),
                typeof(HluDataSet.lut_secondaryDataTable),
                typeof(HluDataSet.lut_secondary_bap_habitatDataTable),
                typeof(HluDataSet.lut_primary_secondaryDataTable),
                typeof(HluDataSet.lut_habitat_type_primaryDataTable),
                typeof(HluDataSet.lut_habitat_type_secondaryDataTable),
                typeof(HluDataSet.lut_ihs_primary_secondaryDataTable),
                typeof(HluDataSet.lut_osmm_habitat_xrefDataTable),
                typeof(HluDataSet.lut_ihs_complexDataTable),
                typeof(HluDataSet.lut_ihs_formationDataTable),
                typeof(HluDataSet.lut_ihs_habitatDataTable),
                typeof(HluDataSet.lut_ihs_managementDataTable),
                typeof(HluDataSet.lut_ihs_matrixDataTable),
                typeof(HluDataSet.lut_importanceDataTable),
                typeof(HluDataSet.lut_last_incidDataTable),
                typeof(HluDataSet.lut_legacy_habitatDataTable),
                typeof(HluDataSet.lut_operationDataTable),
                typeof(HluDataSet.lut_osmm_updates_spatialDataTable),
                typeof(HluDataSet.lut_osmm_updates_processDataTable),
                typeof(HluDataSet.lut_osmm_updates_changeDataTable),
                typeof(HluDataSet.lut_processDataTable),
                typeof(HluDataSet.lut_reasonDataTable),
                typeof(HluDataSet.lut_site_idDataTable),
                typeof(HluDataSet.lut_sourcesDataTable),
                typeof(HluDataSet.lut_userDataTable),
                typeof(HluDataSet.lut_versionDataTable) ];

        private static Type[] LookupTableTypes = value1;

        #endregion Fields

        #region Table Adapters

        public HluTableAdapter<HluDataSet.exportsDataTable, HluDataSet.exportsRow> exportsTableAdapter
        {
            get
            {
                return _exportsTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _exportsTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.exports_field_typesDataTable, HluDataSet.exports_field_typesRow> exports_field_typesTableAdapter
        {
            get
            {
                return _exports_field_typesTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _exports_field_typesTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.exports_fieldsDataTable, HluDataSet.exports_fieldsRow> exports_fieldsTableAdapter
        {
            get
            {
                return _exports_fieldsTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _exports_fieldsTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_versionDataTable, HluDataSet.lut_versionRow> lut_versionTableAdapter
        {
            get
            {
                return _lut_versionTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_versionTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.historyDataTable, HluDataSet.historyRow> historyTableAdapter
        {
            get
            {
                return _historyTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _historyTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incidDataTable, HluDataSet.incidRow> incidTableAdapter
        {
            get
            {
                return _incidTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incidTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_bapDataTable, HluDataSet.incid_bapRow> incid_bapTableAdapter
        {
            get
            {
                return _incid_bapTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_bapTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_conditionDataTable, HluDataSet.incid_conditionRow> incid_conditionTableAdapter
        {
            get
            {
                return _incid_conditionTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_conditionTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_secondaryDataTable, HluDataSet.incid_secondaryRow> incid_secondaryTableAdapter
        {
            get
            {
                return _incid_secondaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_secondaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_ihs_complexDataTable, HluDataSet.incid_ihs_complexRow> incid_ihs_complexTableAdapter
        {
            get
            {
                return _incid_ihs_complexTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_ihs_complexTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_ihs_formationDataTable, HluDataSet.incid_ihs_formationRow> incid_ihs_formationTableAdapter
        {
            get
            {
                return _incid_ihs_formationTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_ihs_formationTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_ihs_managementDataTable, HluDataSet.incid_ihs_managementRow> incid_ihs_managementTableAdapter
        {
            get
            {
                return _incid_ihs_managementTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_ihs_managementTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_ihs_matrixDataTable, HluDataSet.incid_ihs_matrixRow> incid_ihs_matrixTableAdapter
        {
            get
            {
                return _incid_ihs_matrixTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_ihs_matrixTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_mm_polygonsDataTable, HluDataSet.incid_mm_polygonsRow> incid_mm_polygonsTableAdapter
        {
            get
            {
                return _incid_mm_polygonsTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_mm_polygonsTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_mm_linesDataTable, HluDataSet.incid_mm_linesRow> incid_mm_linesTableAdapter
        {
            get
            {
                return _incid_mm_linesTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_mm_linesTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_mm_pointsDataTable, HluDataSet.incid_mm_pointsRow> incid_mm_pointsTableAdapter
        {
            get
            {
                return _incid_mm_pointsTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_mm_pointsTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_sourcesDataTable, HluDataSet.incid_sourcesRow> incid_sourcesTableAdapter
        {
            get
            {
                return _incid_sourcesTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_sourcesTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.incid_osmm_updatesDataTable, HluDataSet.incid_osmm_updatesRow> incid_osmm_updatesTableAdapter
        {
            get
            {
                return _incid_osmm_updatesTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _incid_osmm_updatesTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_quality_determinationDataTable, HluDataSet.lut_quality_determinationRow> lut_quality_determinationTableAdapter
        {
            get
            {
                return _lut_quality_determinationTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_quality_determinationTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_quality_interpretationDataTable, HluDataSet.lut_quality_interpretationRow> lut_quality_interpretationTableAdapter
        {
            get
            {
                return _lut_quality_interpretationTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_quality_interpretationTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_boundary_mapDataTable, HluDataSet.lut_boundary_mapRow> lut_boundary_mapTableAdapter
        {
            get
            {
                return _lut_boundary_mapTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_boundary_mapTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_habitat_classDataTable, HluDataSet.lut_habitat_classRow> lut_habitat_classTableAdapter
        {
            get
            {
                return _lut_habitat_classTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_habitat_classTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_habitat_typeDataTable, HluDataSet.lut_habitat_typeRow> lut_habitat_typeTableAdapter
        {
            get
            {
                return _lut_habitat_typeTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_habitat_typeTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_conditionDataTable, HluDataSet.lut_conditionRow> lut_conditionTableAdapter
        {
            get
            {
                return _lut_conditionTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_conditionTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_condition_qualifierDataTable, HluDataSet.lut_condition_qualifierRow> lut_condition_qualifierTableAdapter
        {
            get
            {
                return _lut_condition_qualifierTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_condition_qualifierTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_primary_categoryDataTable, HluDataSet.lut_primary_categoryRow> lut_primary_categoryTableAdapter
        {
            get
            {
                return _lut_primary_categoryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_primary_categoryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_primaryDataTable, HluDataSet.lut_primaryRow> lut_primaryTableAdapter
        {
            get
            {
                return _lut_primaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_primaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_primary_bap_habitatDataTable, HluDataSet.lut_primary_bap_habitatRow> lut_primary_bap_habitatTableAdapter
        {
            get
            {
                return _lut_primary_bap_habitatTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_primary_bap_habitatTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_secondary_groupDataTable, HluDataSet.lut_secondary_groupRow> lut_secondary_groupTableAdapter
        {
            get
            {
                return _lut_secondary_groupTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_secondary_groupTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_secondaryDataTable, HluDataSet.lut_secondaryRow> lut_secondaryTableAdapter
        {
            get
            {
                return _lut_secondaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_secondaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_secondary_bap_habitatDataTable, HluDataSet.lut_secondary_bap_habitatRow> lut_secondary_bap_habitatTableAdapter
        {
            get
            {
                return _lut_secondary_bap_habitatTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_secondary_bap_habitatTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_primary_secondaryDataTable, HluDataSet.lut_primary_secondaryRow> lut_primary_secondaryTableAdapter
        {
            get
            {
                return _lut_primary_secondaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_primary_secondaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_habitat_type_primaryDataTable, HluDataSet.lut_habitat_type_primaryRow> lut_habitat_type_primaryTableAdapter
        {
            get
            {
                return _lut_habitat_type_primaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_habitat_type_primaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_habitat_type_secondaryDataTable, HluDataSet.lut_habitat_type_secondaryRow> lut_habitat_type_secondaryTableAdapter
        {
            get
            {
                return _lut_habitat_type_secondaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_habitat_type_secondaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_primary_secondaryDataTable, HluDataSet.lut_ihs_primary_secondaryRow> lut_ihs_primary_secondaryTableAdapter
        {
            get
            {
                return _lut_ihs_primary_secondaryTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_primary_secondaryTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_osmm_habitat_xrefDataTable, HluDataSet.lut_osmm_habitat_xrefRow> lut_osmm_habitat_xrefTableAdapter
        {
            get
            {
                return _lut_osmm_habitat_xrefTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_osmm_habitat_xrefTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_complexDataTable, HluDataSet.lut_ihs_complexRow> lut_ihs_complexTableAdapter
        {
            get
            {
                return _lut_ihs_complexTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_complexTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_formationDataTable, HluDataSet.lut_ihs_formationRow> lut_ihs_formationTableAdapter
        {
            get
            {
                return _lut_ihs_formationTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_formationTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_habitatDataTable, HluDataSet.lut_ihs_habitatRow> lut_ihs_habitatTableAdapter
        {
            get
            {
                return _lut_ihs_habitatTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_habitatTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_managementDataTable, HluDataSet.lut_ihs_managementRow> lut_ihs_managementTableAdapter
        {
            get
            {
                return _lut_ihs_managementTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_managementTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_ihs_matrixDataTable, HluDataSet.lut_ihs_matrixRow> lut_ihs_matrixTableAdapter
        {
            get
            {
                return _lut_ihs_matrixTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_ihs_matrixTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_importanceDataTable, HluDataSet.lut_importanceRow> lut_importanceTableAdapter
        {
            get
            {
                return _lut_importanceTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_importanceTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_last_incidDataTable, HluDataSet.lut_last_incidRow> lut_last_incidTableAdapter
        {
            get
            {
                return _lut_last_incidTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_last_incidTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_legacy_habitatDataTable, HluDataSet.lut_legacy_habitatRow> lut_legacy_habitatTableAdapter
        {
            get
            {
                return _lut_legacy_habitatTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_legacy_habitatTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_operationDataTable, HluDataSet.lut_operationRow> lut_operationTableAdapter
        {
            get
            {
                return _lut_operationTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_operationTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_osmm_updates_spatialDataTable, HluDataSet.lut_osmm_updates_spatialRow> lut_osmm_updates_spatialTableAdapter
        {
            get
            {
                return _lut_osmm_updates_spatialTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_osmm_updates_spatialTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_osmm_updates_processDataTable, HluDataSet.lut_osmm_updates_processRow> lut_osmm_updates_processTableAdapter
        {
            get
            {
                return _lut_osmm_updates_processTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_osmm_updates_processTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_osmm_updates_changeDataTable, HluDataSet.lut_osmm_updates_changeRow> lut_osmm_updates_changeTableAdapter
        {
            get
            {
                return _lut_osmm_updates_changeTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_osmm_updates_changeTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_processDataTable, HluDataSet.lut_processRow> lut_processTableAdapter
        {
            get
            {
                return _lut_processTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_processTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_reasonDataTable, HluDataSet.lut_reasonRow> lut_reasonTableAdapter
        {
            get
            {
                return _lut_reasonTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_reasonTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_site_idDataTable, HluDataSet.lut_site_idRow> lut_site_idTableAdapter
        {
            get
            {
                return _lut_site_idTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_site_idTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_sourcesDataTable, HluDataSet.lut_sourcesRow> lut_sourcesTableAdapter
        {
            get
            {
                return _lut_sourcesTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_sourcesTableAdapter = value;
            }
        }

        public HluTableAdapter<HluDataSet.lut_userDataTable, HluDataSet.lut_userRow> lut_userTableAdapter
        {
            get
            {
                return _lut_userTableAdapter;
            }
            set
            {
                if (!MatchTableAdapterConnection(value.Connection))
                    throw new ArgumentException(_sameConnErrorMsg);
                _lut_userTableAdapter = value;
            }
        }

        #endregion Table Adapters

        #region Properties

        public UpdateOrderOption UpdateOrder
        {
            get
            {
                return _updateOrder;
            }
            set
            {
                _updateOrder = value;
            }
        }

        public bool BackupDataSetBeforeUpdate
        {
            get
            {
                return _backupDataSetBeforeUpdate;
            }
            set
            {
                _backupDataSetBeforeUpdate = value;
            }
        }

        [Browsable(false)]
        public IDbConnection Connection
        {
            get
            {
                return _db.Connection;
            }
        }

        [Browsable(false)]
        public int TableAdapterInstanceCount
        {
            get
            {
                int count = 0;

                if (_exportsTableAdapter != null)
                    count++;

                if (_exports_field_typesTableAdapter != null)
                    count++;

                if (_exports_fieldsTableAdapter != null)
                    count++;

                if (_historyTableAdapter != null)
                    count++;

                if (_incidTableAdapter != null)
                    count++;

                if (_incid_bapTableAdapter != null)
                    count++;

                if (_incid_conditionTableAdapter != null)
                    count++;

                if (_incid_secondaryTableAdapter != null)
                    count++;

                if (_incid_ihs_complexTableAdapter != null)
                    count++;

                if (_incid_ihs_formationTableAdapter != null)
                    count++;

                if (_incid_ihs_managementTableAdapter != null)
                    count++;

                if (_incid_ihs_matrixTableAdapter != null)
                    count++;

                if (_incid_mm_polygonsTableAdapter != null)
                    count++;

                if (_incid_mm_linesTableAdapter != null)
                    count++;

                if (_incid_mm_pointsTableAdapter != null)
                    count++;

                if (_incid_sourcesTableAdapter != null)
                    count++;

                if (_incid_osmm_updatesTableAdapter != null)
                    count++;

                if (_lut_quality_determinationTableAdapter != null)
                    count++;

                if (_lut_quality_interpretationTableAdapter != null)
                    count++;

                if (_lut_boundary_mapTableAdapter != null)
                    count++;

                if (_lut_habitat_classTableAdapter != null)
                    count++;

                if (_lut_habitat_typeTableAdapter != null)
                    count++;

                if (_lut_conditionTableAdapter != null)
                    count++;

                if (_lut_condition_qualifierTableAdapter != null)
                    count++;

                if (_lut_primary_categoryTableAdapter != null)
                    count++;

                if (_lut_primaryTableAdapter != null)
                    count++;

                if (_lut_primary_bap_habitatTableAdapter != null)
                    count++;

                if (_lut_secondary_groupTableAdapter != null)
                    count++;

                if (_lut_secondaryTableAdapter != null)
                    count++;

                if (_lut_secondary_bap_habitatTableAdapter != null)
                    count++;

                if (_lut_primary_secondaryTableAdapter != null)
                    count++;

                if (_lut_habitat_type_primaryTableAdapter != null)
                    count++;

                if (_lut_habitat_type_secondaryTableAdapter != null)
                    count++;

                if (_lut_ihs_primary_secondaryTableAdapter != null)
                    count++;

                if (_lut_osmm_habitat_xrefTableAdapter != null)
                    count++;

                if (_lut_ihs_complexTableAdapter != null)
                    count++;

                if (_lut_ihs_formationTableAdapter != null)
                    count++;

                if (_lut_ihs_habitatTableAdapter != null)
                    count++;

                if (_lut_ihs_managementTableAdapter != null)
                    count++;

                if (_lut_ihs_matrixTableAdapter != null)
                    count++;

                if (_lut_importanceTableAdapter != null)
                    count++;

                if (_lut_last_incidTableAdapter != null)
                    count++;

                if (_lut_operationTableAdapter != null)
                    count++;

                if (_lut_osmm_updates_spatialTableAdapter != null)
                    count++;

                if (_lut_osmm_updates_processTableAdapter != null)
                    count++;

                if (_lut_osmm_updates_changeTableAdapter != null)
                    count++;

                if (_lut_processTableAdapter != null)
                    count++;

                if (_lut_reasonTableAdapter != null)
                    count++;

                if (_lut_site_idTableAdapter != null)
                    count++;

                if (_lut_sourcesTableAdapter != null)
                    count++;

                if (_lut_userTableAdapter != null)
                    count++;

                if (_lut_versionTableAdapter != null)
                    count++;

                return count;
            }
        }

        #endregion Properties

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the TableAdapterManager class.
        /// </summary>
        /// <param name="db">The database connection to use for the table adapters.</param>
        /// <param name="createAdapters">Specifies which table adapters to create.</param>
        /// <exception cref="ArgumentException"></exception>
        internal TableAdapterManager(DbBase db, Scope createAdapters)
        {
            // Check parameters.
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(db.Connection);

            // Validate that the provided DbBase is for an HLU database.
            string errorMessage;
            if (!IsHluDataSet(db, out errorMessage))
                throw new ArgumentException(errorMessage, nameof(db));

            // Store reference to DbBase.
            _db = db;

            // Create dictionary to match DataTable types to TableAdapter properties.
            _tableAdapterMatches = (from pt in typeof(HluDataSet).GetProperties()
                                    from pa in GetType().GetProperties().Where(pi => pi.PropertyType.GetGenericArguments().Length != 0)
                                    where pa.PropertyType.GetGenericArguments().Contains(pt.PropertyType)
                                    select new
                                    {
                                        key = pt.PropertyType,
                                        value = pa
                                    }
                                    ).ToDictionary(kv => kv.key, kv => kv.value);

            // Create TableAdapter instances as specified.
            try
            {
                switch (createAdapters)
                {
                    case Scope.DataNoMMPolygonsHistory:
                        CreateAdaptersData();
                        break;

                    case Scope.Data:
                        CreateAdaptersData();
                        CreateAdapterMMPolygons();
                        break;

                    case Scope.Lookup:
                        CreateAdaptersLut();
                        break;

                    case Scope.AllButMMPolygonsHistory:
                        CreateAdaptersData();
                        CreateAdaptersLut();
                        break;

                    case Scope.All:
                        CreateAdaptersData();
                        CreateAdapterMMPolygons();
                        CreateAdaptersLut();
                        break;
                }
            }
            catch { throw; }
        }

        /// <summary>
        /// Determines whether the specified database connection points to a valid HLU data set.
        /// </summary>
        /// <remarks>If the method returns false, the error message provides details about missing or
        /// mismatched tables and columns required for an HLU data set. The method does not throw exceptions for schema
        /// mismatches; instead, it reports issues via the errorMessage parameter.</remarks>
        /// <param name="db">The database connection to validate as an HLU data set. Must not be null and should be open and ready for
        /// schema queries.</param>
        /// <param name="errorMessage">When this method returns, contains an error message describing the schema issues if the database is not a
        /// valid HLU data set; otherwise, null.</param>
        /// <returns>true if the database schema matches the expected HLU data set structure; otherwise, false.</returns>
        /// <summary>
        /// Indicates whether all optional IHS tables exist in the database last checked.
        /// </summary>
        public static bool IhsTablesAvailable { get; private set; } = true;

        /// <summary>
        /// The names of the IHS tables that are missing when only some (not all) of them
        /// are missing; otherwise empty.
        /// </summary>
        public static string[] IhsMissingTables { get; private set; } = [];

        private static bool IsIhsTable(string typeName)
        {
            return typeName.Contains("ihs", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsHluDataSet(DbBase db, out string errorMessage)
        {
            errorMessage = null;

            // Get the schema information from the database.
            try
            {
                DataTable schemaTable = db.GetSchema("Columns", db.RestrictionNameSchema, db.DefaultSchema,
                    (DbConnection)db.Connection, (DbTransaction)db.Transaction);

                if (schemaTable != null)
                {
                    HashSet<string> schemaTableNames = new(
                        schemaTable.AsEnumerable().Select(r => r.Field<string>("TABLE_NAME")),
                        StringComparer.OrdinalIgnoreCase);

                    // IHS tables are optional.
                    string[] ihsTableNames = [.. DataTableTypes.Concat(LookupTableTypes)
                        .Where(t => IsIhsTable(t.Name))
                        .Select(t => t.Name.Remove(t.Name.Length - 9))];
                    string[] missingIhsTables = [.. ihsTableNames.Where(n => !schemaTableNames.Contains(n))];
                    IhsTablesAvailable = missingIhsTables.Length == 0;
                    IhsMissingTables = (missingIhsTables.Length > 0 && missingIhsTables.Length < ihsTableNames.Length)
                        ? missingIhsTables : [];

                    var cols = from t in DataTableTypes
                               where !IsIhsTable(t.Name) || schemaTableNames.Contains(t.Name.Remove(t.Name.Length - 9))
                               from c in t.GetProperties().Where(pi => pi.PropertyType == typeof(DataColumn))
                               select new
                               {
                                   Table = t.Name.Remove(t.Name.Length - 9),
                                   Column = c.Name.Remove(c.Name.Length - 6)
                               };

                    string[][] missingSchemaElems = [.. (from c in cols
                                                     let schema = from r in schemaTable.AsEnumerable()
                                                                  select new
                                                                  {
                                                                      Table = r.Field<string>("TABLE_NAME"),
                                                                      Column = r.Field<string>("COLUMN_NAME")
                                                                  }
                                                     where !schema.Any(s => s.Column == c.Column && s.Table == c.Table)
                                                     select new string[] { db.QuoteIdentifier(c.Table), db.QuoteIdentifier(c.Column) }
                                                     )];

                    if (missingSchemaElems.Length > 0)
                    {
                        StringBuilder messageText = new();
                        int i = 0;
                        while (i < missingSchemaElems.Length)
                        {
                            string table = missingSchemaElems[i][0];
                            messageText.Append("\n\nTable: ").Append(table);
                            StringBuilder columnList = new();
                            while (i < missingSchemaElems.Length && missingSchemaElems[i][0] == table)
                            {
                                columnList.Append(", ").Append(missingSchemaElems[i++][1]);
                            }
                            if (columnList.Length > 0)
                                messageText.Append(columnList.Remove(0, 1).Insert(0, "\nColumns:"));
                        }
                        errorMessage = string.Format("Connection does not point to a valid HLU database." +
                            "\nBad schema objects: {0}", messageText);
                        return false;
                    }
                    else
                    {
                        return true;
                    }
                }
                else
                {
                    errorMessage = "Failed to get schema information from database.";
                }
            }
            catch (Exception ex) { errorMessage = ex.Message; }

            return false;
        }

        /// <summary>
        /// Initializes the data adapters required for database operations within the current context.
        /// </summary>
        /// <remarks>This method sets up multiple table adapters using the current database connection. It
        /// should be called before performing any operations that depend on these adapters. This method is intended for
        /// internal use and is not thread-safe.</remarks>
        private void CreateAdaptersData()
        {
            try
            {
                _historyTableAdapter = new(_db);
                _incidTableAdapter = new(_db);
                _incid_bapTableAdapter = new(_db);
                _incid_conditionTableAdapter = new(_db);
                _incid_secondaryTableAdapter = new(_db);
                _incid_ihs_complexTableAdapter = new(_db);
                _incid_ihs_formationTableAdapter = new(_db);
                _incid_ihs_managementTableAdapter = new(_db);
                _incid_ihs_matrixTableAdapter = new(_db);
                _incid_sourcesTableAdapter = new(_db);
                _incid_osmm_updatesTableAdapter = new(_db);
            }
            catch { throw; }
        }

        /// <summary>
        /// Initializes the MM Polygons table adapter.
        /// </summary>
        private void CreateAdapterMMPolygons()
        {
            _incid_mm_polygonsTableAdapter = new(_db);
        }

        /// <summary>
        /// Initializes the MM Lines table adapter.
        /// </summary>
        private void CreateAdapterMMLines()
        {
            _incid_mm_linesTableAdapter = new(_db);
        }

        /// <summary>
        /// Initializes the MM Points table adapter.
        /// </summary>
        private void CreateAdapterMMPoints()
        {
            _incid_mm_pointsTableAdapter = new(_db);
        }

        /// <summary>
        /// Initializes the lookup table adapters required for database operations within the current context.
        /// </summary>
        private void CreateAdaptersLut()
        {
            try
            {
                _exportsTableAdapter = new(_db);
                _exports_field_typesTableAdapter = new(_db);
                _exports_fieldsTableAdapter = new(_db);
                _lut_quality_determinationTableAdapter = new(_db);
                _lut_quality_interpretationTableAdapter = new(_db);
                _lut_boundary_mapTableAdapter = new(_db);
                _lut_habitat_classTableAdapter = new(_db);
                _lut_habitat_typeTableAdapter = new(_db);
                _lut_conditionTableAdapter = new(_db);
                _lut_condition_qualifierTableAdapter = new(_db);
                _lut_primary_categoryTableAdapter = new(_db);
                _lut_primaryTableAdapter = new(_db);
                _lut_primary_bap_habitatTableAdapter = new(_db);
                _lut_secondary_groupTableAdapter = new(_db);
                _lut_secondaryTableAdapter = new(_db);
                _lut_secondary_bap_habitatTableAdapter = new(_db);
                _lut_primary_secondaryTableAdapter = new(_db);
                _lut_habitat_type_primaryTableAdapter = new(_db);
                _lut_habitat_type_secondaryTableAdapter = new(_db);
                _lut_ihs_primary_secondaryTableAdapter = new(_db);
                _lut_osmm_habitat_xrefTableAdapter = new(_db);
                _lut_ihs_complexTableAdapter = new(_db);
                _lut_ihs_formationTableAdapter = new(_db);
                _lut_ihs_habitatTableAdapter = new(_db);
                _lut_ihs_managementTableAdapter = new(_db);
                _lut_ihs_matrixTableAdapter = new(_db);
                _lut_importanceTableAdapter = new(_db);
                _lut_last_incidTableAdapter = new(_db);
                _lut_legacy_habitatTableAdapter = new(_db);
                _lut_operationTableAdapter = new(_db);
                _lut_osmm_updates_spatialTableAdapter = new(_db);
                _lut_osmm_updates_processTableAdapter = new(_db);
                _lut_osmm_updates_changeTableAdapter = new(_db);
                _lut_processTableAdapter = new(_db);
                _lut_reasonTableAdapter = new(_db);
                _lut_site_idTableAdapter = new(_db);
                _lut_sourcesTableAdapter = new(_db);
                _lut_userTableAdapter = new(_db);
                _lut_versionTableAdapter = new(_db);
            }
            catch { throw; }
        }

        #endregion Constructor

        #region Fill

        /// <summary>
        /// Fills the specified HluDataSet with data from the database based on the specified scope.
        /// </summary>
        /// <summary>
        /// Fills all lookup tables one at a time and logs which table causes a ConstraintException.
        /// This is a diagnostic helper — replace the normal Fill(Scope.Lookup) call with this
        /// method temporarily to identify duplicate-key rows in the database.
        /// </summary>
        /// <param name="hluDS">The HLU DataSet to fill.</param>
        public void FillLookupTablesWithDiagnostics(HluDataSet hluDS)
        {
            if (hluDS == null)
                return;

            foreach (Type tableType in LookupTableTypes)
            {
                try
                {
                    Fill(hluDS, tableType, false);
                }
                catch (System.Data.ConstraintException ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"CONSTRAINT VIOLATION in table '{tableType.Name}': {ex.Message}");
                    throw;
                }
                catch (System.Reflection.TargetInvocationException tiEx)
                    when (tiEx.InnerException is System.Data.ConstraintException cEx)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"CONSTRAINT VIOLATION in table '{tableType.Name}': {cEx.Message}");
                    throw;
                }
            }
        }

        /// <param name="hluDS"></param>
        /// <param name="fillTables"></param>
        /// <param name="clearBeforeFill"></param>
        /// <exception cref="ArgumentException"></exception>
        public void Fill(HluDataSet hluDS, Scope fillTables, bool clearBeforeFill)
        {
            if (hluDS == null)
                throw new ArgumentException(null, nameof(hluDS));

            try
            {
                switch (fillTables)
                {
                    case Scope.DataNoMMPolygonsHistory:
                        Fill(hluDS, DataTableTypes, clearBeforeFill);
                        break;

                    case Scope.Data:
                        Fill(hluDS, DataTableTypes, clearBeforeFill);
                        Fill(hluDS, typeof(HluDataSet.incid_mm_polygonsDataTable), clearBeforeFill);
                        Fill(hluDS, typeof(HluDataSet.historyDataTable), clearBeforeFill);
                        break;

                    case Scope.Lookup:
                        Fill(hluDS, LookupTableTypes, clearBeforeFill);
                        break;

                    case Scope.AllButMMPolygonsHistory:
                        Fill(hluDS, DataTableTypes, clearBeforeFill);
                        Fill(hluDS, LookupTableTypes, clearBeforeFill);
                        break;

                    case Scope.All:
                        Fill(hluDS, LookupTableTypes, clearBeforeFill);
                        Fill(hluDS, DataTableTypes, clearBeforeFill);
                        Fill(hluDS, typeof(HluDataSet.incid_mm_polygonsDataTable), clearBeforeFill);
                        Fill(hluDS, typeof(HluDataSet.historyDataTable), clearBeforeFill);
                        break;
                }
            }
            catch { throw; }
        }

        /// <summary>
        /// Fills one table in the specified HluDataSet.
        /// </summary>
        /// <param name="hluDS"></param>
        /// <param name="tableType"></param>
        /// <param name="clearBeforeFill"></param>
        public void Fill(HluDataSet hluDS, Type tableType, bool clearBeforeFill)
        {
            Fill(hluDS, [tableType], clearBeforeFill);
        }

        /// <summary>
        /// Fills one table in the specified HluDataSet with a where clause.
        /// </summary>
        /// <param name="hluDS"></param>
        /// <param name="tableType"></param>
        /// <param name="whereClause"></param>
        /// <param name="clearBeforeFill"></param>
        public void Fill(HluDataSet hluDS, Type tableType, string whereClause, bool clearBeforeFill)
        {
            Fill(hluDS, [tableType], [whereClause], clearBeforeFill);
        }

        /// <summary>
        /// Fills the specified tables in the HluDataSet.
        /// </summary>
        /// <param name="hluDS"></param>
        /// <param name="tableTypes"></param>
        /// <param name="clearBeforeFill"></param>
        public void Fill(HluDataSet hluDS, Type[] tableTypes, bool clearBeforeFill)
        {
            try
            {
                foreach (Type tableType in tableTypes)
                {
                    // IHS tables are optional so don't try to fill them if missing.
                    if (IsIhsTable(tableType.Name) && !IhsTablesAvailable)
                        continue;

                    PropertyInfo adapterPropertyInfo;
                    PropertyInfo tablePropertyInfo;
                    object adapterProperty;

                    if (FillShared(hluDS, tableType, clearBeforeFill, out adapterPropertyInfo,
                        out tablePropertyInfo, out adapterProperty))
                    {
                        MethodInfo fillMethodInfo =
                            adapterPropertyInfo.PropertyType.GetMethod("Fill", [tableType]);

                        try
                        {
                            fillMethodInfo.Invoke(adapterProperty, [
                                hluDS.GetType().InvokeMember(tablePropertyInfo.Name,
                                BindingFlags.GetProperty, null, hluDS, null) ]);
                        }
                        catch when (IsIhsTable(tableType.Name) && !IhsTablesAvailable)
                        {
                            // IHS tables are optional.
                        }
                    }
                    else
                    {
                        throw new ArgumentException("table",
                            string.Format("Table '{0}' is not a member of HluDataSet.", tableType.Name));
                    }
                }
            }
            catch { throw; }
        }

        /// <summary>
        /// Fills the specified tables in the HluDataSet with where clauses.
        /// </summary>
        /// <param name="hluDS"></param>
        /// <param name="tableTypes"></param>
        /// <param name="whereClauses"></param>
        /// <param name="clearBeforeFill"></param>
        public void Fill(HluDataSet hluDS, Type[] tableTypes, string[] whereClauses, bool clearBeforeFill)
        {
            try
            {
                for (int i = 0; i < tableTypes.Length; i++)
                {
                    Type tableType = tableTypes[i];

                    PropertyInfo adapterPropertyInfo;
                    PropertyInfo tablePropertyInfo;
                    object adapterProperty;

                    if (FillShared(hluDS, tableType, clearBeforeFill, out adapterPropertyInfo,
                        out tablePropertyInfo, out adapterProperty))
                    {
                        MethodInfo fillMethodInfo = adapterPropertyInfo.PropertyType.GetMethod("Fill",
                            [tableType, typeof(string)]);

                        try
                        {
                            fillMethodInfo.Invoke(adapterProperty, [
                                hluDS.GetType().InvokeMember(tablePropertyInfo.Name,
                                BindingFlags.GetProperty, null, hluDS, null), whereClauses[i] ]);
                        }
                        catch when (IsIhsTable(tableType.Name) && !IhsTablesAvailable)
                        {
                            // IHS tables are optional.
                        }
                    }
                    else
                    {
                        throw new ArgumentException("table",
                            string.Format("Table '{0}' is not a member of HluDataSet.", tableType.Name));
                    }
                }
            }
            catch { throw; }
        }

        /// <summary>
        /// Shared code for filling one table.
        /// </summary>
        /// <param name="hluDS"></param>
        /// <param name="tableType"></param>
        /// <param name="clearBeforeFill"></param>
        /// <param name="adapterPropertyInfo"></param>
        /// <param name="tablePropertyInfo"></param>
        /// <param name="adapterProperty"></param>
        /// <returns></returns>
        private bool FillShared(HluDataSet hluDS, Type tableType, bool clearBeforeFill,
            out PropertyInfo adapterPropertyInfo, out PropertyInfo tablePropertyInfo, out object adapterProperty)
        {
            tablePropertyInfo = null;
            adapterProperty = null;

            if (_tableAdapterMatches.TryGetValue(tableType, out adapterPropertyInfo))
            {
                tablePropertyInfo = typeof(HluDataSet).GetProperties().Single(pi => pi.PropertyType == tableType);

                adapterProperty = GetType().InvokeMember(adapterPropertyInfo.Name,
                     BindingFlags.GetProperty, null, this, null);

                PropertyInfo clearBeforeFillPropertyInfo = adapterProperty.GetType().GetProperty("ClearBeforeFill");

                bool previousClearBeforeFill = (bool)clearBeforeFillPropertyInfo.GetValue(adapterProperty, null);

                adapterProperty.GetType().GetProperty("ClearBeforeFill")
                    .SetValue(adapterProperty, clearBeforeFill, null);
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Fills one table using the specified adapter.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="R"></typeparam>
        /// <param name="adapter"></param>
        /// <param name="table"></param>
        /// <param name="clearBeforeFill"></param>
        private void FillOneTable<T, R>(HluTableAdapter<T, R> adapter, T table, bool clearBeforeFill)
            where T : DataTable, new()
            where R : DataRow
        {
            if (adapter == null || table == null)
                return;

            bool previousClearBeforeFill = adapter.ClearBeforeFill;

            try
            {
                adapter.ClearBeforeFill = clearBeforeFill;
                adapter.Fill(table);
            }
            catch
            {
                adapter.ClearBeforeFill = previousClearBeforeFill;
                throw;
            }
        }

        #endregion Fill

        #region Update

        /// <summary>
        /// Prepares one adapter for update operation.
        /// </summary>
        /// <typeparam name="T">The type of the data table.</typeparam>
        /// <typeparam name="R">The type of the data row.</typeparam>
        /// <param name="tableAdapter">The table adapter to prepare for update.</param>
        /// <param name="adaptersWithAcceptChangesDuringUpdate">A list of adapters with AcceptChangesDuringUpdate set to true.</param>
        private void PrepareUpdate<T, R>(HluTableAdapter<T, R> tableAdapter,
            ref List<DataAdapter> adaptersWithAcceptChangesDuringUpdate)
            where T : DataTable, new()
            where R : DataRow
        {
            if (tableAdapter != null)
            {
                DataAdapter dataAdapter = tableAdapter as DataAdapter;
                if (dataAdapter.AcceptChangesDuringUpdate)
                {
                    dataAdapter.AcceptChangesDuringUpdate = false;
                    adaptersWithAcceptChangesDuringUpdate.Add(dataAdapter);
                }
            }
        }

        /// <summary>
        /// Perfom Update for one adapter.
        /// </summary>
        /// <typeparam name="T">The type of the data table.</typeparam>
        /// <typeparam name="R">The type of the data row.</typeparam>
        /// <param name="adapter">The table adapter to use for the update.</param>
        /// <param name="table">The data table containing the rows to update.</param>
        /// <param name="allChangedRows">A list to collect all changed rows.</param>
        /// <param name="allAddedRows">A list to collect all added rows.</param>
        /// <param name="result">The total number of rows affected.</param>
        private void UpdateUpdatedRows<T, R>(HluTableAdapter<T, R> adapter, T table,
            List<DataRow> allChangedRows, List<DataRow> allAddedRows, ref int result)
            where T : DataTable, new()
            where R : DataRow
        {
            if (adapter != null)
            {
                R[] updatedRows = (R[])table.Select(null, null, DataViewRowState.ModifiedCurrent);
                updatedRows = GetRealUpdatedRows(updatedRows, allAddedRows);
                int affected;
                if (updatedRows != null && 0 < updatedRows.Length)
                {
                    if ((affected = adapter.Update(updatedRows)) != -1)
                        result += affected;
                    allChangedRows.AddRange(updatedRows);
                }
            }
        }

        /// <summary>
        /// Perfom Insert for one adapter.
        /// </summary>
        /// <typeparam name="T">The type of the data table.</typeparam>
        /// <typeparam name="R">The type of the data row.</typeparam>
        /// <param name="adapter">The table adapter to use for the insert.</param>
        /// <param name="table">The data table containing the rows to insert.</param>
        /// <param name="allAddedRows">A list to collect all added rows.</param>
        /// <param name="result">The total number of rows affected.</param>
        private void UpdateInsertedRows<T, R>(HluTableAdapter<T, R> adapter, T table,
            List<DataRow> allAddedRows, ref int result)
            where T : DataTable, new()
            where R : DataRow
        {
            if (adapter != null)
            {
                R[] addedRows = (R[])table.Select(null, null, DataViewRowState.Added);
                int affected;
                if (addedRows != null && 0 < addedRows.Length)
                {
                    if ((affected = adapter.Update(addedRows)) != -1)
                        result += affected;
                    allAddedRows.AddRange(addedRows);
                }
            }
        }

        /// <summary>
        /// Perfom Delete for one adapter.
        /// </summary>
        /// <typeparam name="T">The type of the data table.</typeparam>
        /// <typeparam name="R">The type of the data row.</typeparam>
        /// <param name="adapter">The table adapter to use for the delete.</param>
        /// <param name="table">The data table containing the rows to delete.</param>
        /// <param name="allChangedRows">A list to collect all changed rows.</param>
        /// <param name="result">The total number of rows affected.</param>
        private void UpdateDeletedRows<T, R>(HluTableAdapter<T, R> adapter, T table,
            List<DataRow> allChangedRows, ref int result)
            where T : DataTable, new()
            where R : DataRow
        {
            if (adapter != null)
            {
                R[] deletedRows = (R[])table.Select(null, null, DataViewRowState.Deleted);
                int affected;
                if (deletedRows != null && 0 < deletedRows.Length)
                {
                    if ((affected = adapter.Update(deletedRows)) != -1)
                        result += affected;
                    allChangedRows.AddRange(deletedRows);
                }
            }
        }

        /// <summary>
        ///Update rows in top-down order.
        ///</summary>
        private int UpdateUpdatedRows(HluDataSet dataSet, List<DataRow> allChangedRows, List<DataRow> allAddedRows)
        {
            int result = 0;

            UpdateUpdatedRows(_lut_habitat_classTableAdapter, dataSet.lut_habitat_class,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_habitatTableAdapter, dataSet.lut_ihs_habitat,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_userTableAdapter, dataSet.lut_user,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_boundary_mapTableAdapter, dataSet.lut_boundary_map,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_habitat_typeTableAdapter, dataSet.lut_habitat_type,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_conditionTableAdapter, dataSet.lut_condition,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_condition_qualifierTableAdapter, dataSet.lut_condition_qualifier,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_primary_categoryTableAdapter, dataSet.lut_primary_category,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_primaryTableAdapter, dataSet.lut_primary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_primary_bap_habitatTableAdapter, dataSet.lut_primary_bap_habitat,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_secondary_groupTableAdapter, dataSet.lut_secondary_group,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_secondaryTableAdapter, dataSet.lut_secondary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_secondary_bap_habitatTableAdapter, dataSet.lut_secondary_bap_habitat,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_primary_secondaryTableAdapter, dataSet.lut_primary_secondary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_habitat_type_primaryTableAdapter, dataSet.lut_habitat_type_primary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_habitat_type_secondaryTableAdapter, dataSet.lut_habitat_type_secondary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_primary_secondaryTableAdapter, dataSet.lut_ihs_primary_secondary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_osmm_habitat_xrefTableAdapter, dataSet.lut_osmm_habitat_xref,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_reasonTableAdapter, dataSet.lut_reason,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_complexTableAdapter, dataSet.lut_ihs_complex,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_sourcesTableAdapter, dataSet.lut_sources,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_matrixTableAdapter, dataSet.lut_ihs_matrix,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_exportsTableAdapter, dataSet.exports,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_operationTableAdapter, dataSet.lut_operation,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_importanceTableAdapter, dataSet.lut_importance,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_managementTableAdapter, dataSet.lut_ihs_management,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_ihs_formationTableAdapter, dataSet.lut_ihs_formation,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_processTableAdapter, dataSet.lut_process,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_mm_polygonsTableAdapter, dataSet.incid_mm_polygons,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incidTableAdapter, dataSet.incid,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_conditionTableAdapter, dataSet.incid_condition,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_secondaryTableAdapter, dataSet.incid_secondary,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_quality_determinationTableAdapter, dataSet.lut_quality_determination,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_quality_interpretationTableAdapter, dataSet.lut_quality_interpretation,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_bapTableAdapter, dataSet.incid_bap,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_ihs_complexTableAdapter, dataSet.incid_ihs_complex,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_last_incidTableAdapter, dataSet.lut_last_incid,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_versionTableAdapter, dataSet.lut_version,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_historyTableAdapter, dataSet.history,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_site_idTableAdapter, dataSet.lut_site_id,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_sourcesTableAdapter, dataSet.incid_sources,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_osmm_updatesTableAdapter, dataSet.incid_osmm_updates,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_ihs_matrixTableAdapter, dataSet.incid_ihs_matrix,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_ihs_managementTableAdapter, dataSet.incid_ihs_management,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_incid_ihs_formationTableAdapter, dataSet.incid_ihs_formation,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_osmm_updates_spatialTableAdapter, dataSet.lut_osmm_updates_spatial,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_osmm_updates_processTableAdapter, dataSet.lut_osmm_updates_process,
                allChangedRows, allAddedRows, ref result);

            UpdateUpdatedRows(_lut_osmm_updates_changeTableAdapter, dataSet.lut_osmm_updates_change,
                allChangedRows, allAddedRows, ref result);

            return result;
        }

        /// <summary>
        ///Insert rows in top-down order.
        ///</summary>
        private int UpdateInsertedRows(HluDataSet dataSet, List<DataRow> allAddedRows)
        {
            int result = 0;

            UpdateInsertedRows(_lut_habitat_classTableAdapter, dataSet.lut_habitat_class,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_habitatTableAdapter, dataSet.lut_ihs_habitat,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_userTableAdapter, dataSet.lut_user,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_boundary_mapTableAdapter, dataSet.lut_boundary_map,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_habitat_typeTableAdapter, dataSet.lut_habitat_type,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_conditionTableAdapter, dataSet.lut_condition,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_condition_qualifierTableAdapter, dataSet.lut_condition_qualifier,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_primary_categoryTableAdapter, dataSet.lut_primary_category,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_primaryTableAdapter, dataSet.lut_primary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_primary_bap_habitatTableAdapter, dataSet.lut_primary_bap_habitat,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_secondary_groupTableAdapter, dataSet.lut_secondary_group,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_secondaryTableAdapter, dataSet.lut_secondary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_secondary_bap_habitatTableAdapter, dataSet.lut_secondary_bap_habitat,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_primary_secondaryTableAdapter, dataSet.lut_primary_secondary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_habitat_type_primaryTableAdapter, dataSet.lut_habitat_type_primary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_habitat_type_secondaryTableAdapter, dataSet.lut_habitat_type_secondary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_primary_secondaryTableAdapter, dataSet.lut_ihs_primary_secondary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_osmm_habitat_xrefTableAdapter, dataSet.lut_osmm_habitat_xref,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_reasonTableAdapter, dataSet.lut_reason,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_complexTableAdapter, dataSet.lut_ihs_complex,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_sourcesTableAdapter, dataSet.lut_sources,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_matrixTableAdapter, dataSet.lut_ihs_matrix,
                allAddedRows, ref result);

            UpdateInsertedRows(_exportsTableAdapter, dataSet.exports,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_operationTableAdapter, dataSet.lut_operation,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_importanceTableAdapter, dataSet.lut_importance,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_managementTableAdapter, dataSet.lut_ihs_management,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_ihs_formationTableAdapter, dataSet.lut_ihs_formation,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_processTableAdapter, dataSet.lut_process,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_mm_polygonsTableAdapter, dataSet.incid_mm_polygons,
                allAddedRows, ref result);

            UpdateInsertedRows(_incidTableAdapter, dataSet.incid,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_conditionTableAdapter, dataSet.incid_condition,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_secondaryTableAdapter, dataSet.incid_secondary,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_quality_determinationTableAdapter, dataSet.lut_quality_determination,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_quality_interpretationTableAdapter, dataSet.lut_quality_interpretation,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_bapTableAdapter, dataSet.incid_bap,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_ihs_complexTableAdapter, dataSet.incid_ihs_complex,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_last_incidTableAdapter, dataSet.lut_last_incid,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_versionTableAdapter, dataSet.lut_version,
                allAddedRows, ref result);

            UpdateInsertedRows(_historyTableAdapter, dataSet.history,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_site_idTableAdapter, dataSet.lut_site_id,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_sourcesTableAdapter, dataSet.incid_sources,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_osmm_updatesTableAdapter, dataSet.incid_osmm_updates,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_ihs_matrixTableAdapter, dataSet.incid_ihs_matrix,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_ihs_managementTableAdapter, dataSet.incid_ihs_management,
                allAddedRows, ref result);

            UpdateInsertedRows(_incid_ihs_formationTableAdapter, dataSet.incid_ihs_formation,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_osmm_updates_spatialTableAdapter, dataSet.lut_osmm_updates_spatial,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_osmm_updates_processTableAdapter, dataSet.lut_osmm_updates_process,
                allAddedRows, ref result);

            UpdateInsertedRows(_lut_osmm_updates_changeTableAdapter, dataSet.lut_osmm_updates_change,
                allAddedRows, ref result);

            return result;
        }

        /// <summary>
        ///Delete rows in bottom-up order.
        ///</summary>
        private int UpdateDeletedRows(HluDataSet dataSet, List<DataRow> allChangedRows)
        {
            int result = 0;

            UpdateDeletedRows(_incid_ihs_formationTableAdapter, dataSet.incid_ihs_formation,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_ihs_managementTableAdapter, dataSet.incid_ihs_management,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_ihs_matrixTableAdapter, dataSet.incid_ihs_matrix,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_sourcesTableAdapter, dataSet.incid_sources,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_osmm_updatesTableAdapter, dataSet.incid_osmm_updates,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_conditionTableAdapter, dataSet.lut_condition,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_condition_qualifierTableAdapter, dataSet.lut_condition_qualifier,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_primary_categoryTableAdapter, dataSet.lut_primary_category,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_primaryTableAdapter, dataSet.lut_primary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_primary_bap_habitatTableAdapter, dataSet.lut_primary_bap_habitat,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_secondary_groupTableAdapter, dataSet.lut_secondary_group,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_secondaryTableAdapter, dataSet.lut_secondary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_secondary_bap_habitatTableAdapter, dataSet.lut_secondary_bap_habitat,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_primary_secondaryTableAdapter, dataSet.lut_primary_secondary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_habitat_type_primaryTableAdapter, dataSet.lut_habitat_type_primary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_habitat_type_secondaryTableAdapter, dataSet.lut_habitat_type_secondary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_primary_secondaryTableAdapter, dataSet.lut_ihs_primary_secondary,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_osmm_habitat_xrefTableAdapter, dataSet.lut_osmm_habitat_xref,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_site_idTableAdapter, dataSet.lut_site_id,
                allChangedRows, ref result);

            UpdateDeletedRows(_historyTableAdapter, dataSet.history,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_versionTableAdapter, dataSet.lut_version,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_last_incidTableAdapter, dataSet.lut_last_incid,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_ihs_complexTableAdapter, dataSet.incid_ihs_complex,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_bapTableAdapter, dataSet.incid_bap,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_quality_interpretationTableAdapter, dataSet.lut_quality_interpretation,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_quality_determinationTableAdapter, dataSet.lut_quality_determination,
                allChangedRows, ref result);

            UpdateDeletedRows(_incidTableAdapter, dataSet.incid,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_conditionTableAdapter, dataSet.incid_condition,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_secondaryTableAdapter, dataSet.incid_secondary,
                allChangedRows, ref result);

            UpdateDeletedRows(_incid_mm_polygonsTableAdapter, dataSet.incid_mm_polygons,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_processTableAdapter, dataSet.lut_process,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_formationTableAdapter, dataSet.lut_ihs_formation,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_managementTableAdapter, dataSet.lut_ihs_management,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_importanceTableAdapter, dataSet.lut_importance,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_operationTableAdapter, dataSet.lut_operation,
                allChangedRows, ref result);

            UpdateDeletedRows(_exportsTableAdapter, dataSet.exports,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_matrixTableAdapter, dataSet.lut_ihs_matrix,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_sourcesTableAdapter, dataSet.lut_sources,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_complexTableAdapter, dataSet.lut_ihs_complex,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_reasonTableAdapter, dataSet.lut_reason,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_habitat_typeTableAdapter, dataSet.lut_habitat_type,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_boundary_mapTableAdapter, dataSet.lut_boundary_map,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_userTableAdapter, dataSet.lut_user,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_ihs_habitatTableAdapter, dataSet.lut_ihs_habitat,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_habitat_classTableAdapter, dataSet.lut_habitat_class,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_osmm_updates_spatialTableAdapter, dataSet.lut_osmm_updates_spatial,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_osmm_updates_processTableAdapter, dataSet.lut_osmm_updates_process,
                allChangedRows, ref result);

            UpdateDeletedRows(_lut_osmm_updates_changeTableAdapter, dataSet.lut_osmm_updates_change,
                allChangedRows, ref result);

            return result;
        }

        /// <summary>
        ///Remove inserted rows that become updated rows after calling TableAdapter.Update(inserted rows) first
        ///</summary>
        private R[] GetRealUpdatedRows<R>(R[] updatedRows, List<DataRow> allAddedRows)
            where R : DataRow
        {
            if (updatedRows == null || updatedRows.Length < 1)
                return updatedRows;

            if (allAddedRows == null || allAddedRows.Count < 1)
                return updatedRows;

            List<R> realUpdatedRows = [];
            for (int i = 0; i < updatedRows.Length; i++)
            {
                R row = updatedRows[i];
                if (allAddedRows.Contains(row) == false)
                    realUpdatedRows.Add(row);
            }
            return [.. realUpdatedRows];
        }

        /// <summary>
        ///Update all changes to the dataset.
        ///</summary>
        public virtual int UpdateAll(HluDataSet dataSet)
        {
            ArgumentNullException.ThrowIfNull(dataSet);

            if (!dataSet.HasChanges())
                return 0;

            IDbConnection workConnection = Connection ?? throw new ApplicationException("TableAdapterManager contains no connection information." +
                    "Set each TableAdapterManager TableAdapter property to a valid TableAdapter instance.");

            bool workConnOpened = false;
            if ((workConnection.State & ConnectionState.Broken) == ConnectionState.Broken)
            {
                workConnection.Close();
            }

            if (workConnection.State == ConnectionState.Closed)
            {
                workConnection.Open();
                workConnOpened = true;
            }

            if (!_db.BeginTransaction(true, IsolationLevel.ReadCommitted))
                throw new ApplicationException("The transaction cannot begin. The current data connection does not " +
                    "support transactions or the current state is not allowing the transaction to begin.");

            List<DataRow> allChangedRows = [];
            List<DataRow> allAddedRows = [];
            List<DataAdapter> adaptersWithAcceptChangesDuringUpdate = [];
            int result = 0;
            DataSet backupDataSet = null;
            if (BackupDataSetBeforeUpdate)
            {
                backupDataSet = new();
                backupDataSet.Merge(dataSet);
            }

            try
            {
                // ---- Prepare for update -----------
                //
                PrepareUpdate(_exportsTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_historyTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incidTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_conditionTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_secondaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_bapTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_ihs_complexTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_ihs_formationTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_ihs_managementTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_ihs_matrixTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_mm_polygonsTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_sourcesTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_incid_osmm_updatesTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);

                PrepareUpdate(_lut_quality_determinationTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_quality_interpretationTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_boundary_mapTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_habitat_classTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_habitat_typeTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_conditionTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_condition_qualifierTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_primary_categoryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_primaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_primary_bap_habitatTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_secondary_groupTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_secondaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_secondary_bap_habitatTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_primary_secondaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_habitat_type_primaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_habitat_type_secondaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_primary_secondaryTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_osmm_habitat_xrefTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_complexTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_formationTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_habitatTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_managementTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_ihs_matrixTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_importanceTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_last_incidTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_operationTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_osmm_updates_spatialTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_osmm_updates_processTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_osmm_updates_changeTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_processTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_reasonTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_site_idTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_sourcesTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_userTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);
                PrepareUpdate(_lut_versionTableAdapter, ref adaptersWithAcceptChangesDuringUpdate);

                //
                //---- Perform updates -----------
                //
                if (UpdateOrder == UpdateOrderOption.UpdateInsertDelete)
                {
                    result += UpdateUpdatedRows(dataSet, allChangedRows, allAddedRows);
                    result += UpdateInsertedRows(dataSet, allAddedRows);
                }
                else
                {
                    result += UpdateInsertedRows(dataSet, allAddedRows);
                    result += UpdateUpdatedRows(dataSet, allChangedRows, allAddedRows);
                }
                result += UpdateDeletedRows(dataSet, allChangedRows);

                //
                //---- Commit updates -----------
                //
                _db.CommitTransaction();

                if (0 < allAddedRows.Count)
                {
                    DataRow[] rows = new DataRow[allAddedRows.Count];
                    allAddedRows.CopyTo(rows);
                    for (int i = 0; i < rows.Length; i++)
                    {
                        DataRow row = rows[i];
                        row.AcceptChanges();
                    }
                }

                if (0 < allChangedRows.Count)
                {
                    DataRow[] rows = new DataRow[allChangedRows.Count];
                    allChangedRows.CopyTo(rows);
                    for (int i = 0; i < rows.Length; i++)
                    {
                        DataRow row = rows[i];
                        row.AcceptChanges();
                    }
                }
            }
            catch (Exception ex)
            {
                _db.RollbackTransaction();
                // ---- Restore the dataset -----------
                if (BackupDataSetBeforeUpdate)
                {
                    Debug.Assert(backupDataSet != null);
                    dataSet.Clear();
                    dataSet.Merge(backupDataSet);
                }
                else
                {
                    if (0 < allAddedRows.Count)
                    {
                        DataRow[] rows = new DataRow[allAddedRows.Count];
                        allAddedRows.CopyTo(rows);
                        for (int i = 0; i < rows.Length; i++)
                        {
                            DataRow row = rows[i];
                            row.AcceptChanges();
                            row.SetAdded();
                        }
                    }
                }
                // Preserve stack trace and wrap in a meaningful type for the UI layer.
                throw new HLUToolException("Error updating database.", ex);
            }
            finally
            {
                if (workConnOpened)
                    workConnection.Close();

                if (0 < adaptersWithAcceptChangesDuringUpdate.Count)
                {
                    DataAdapter[] adapters = new DataAdapter[adaptersWithAcceptChangesDuringUpdate.Count];
                    adaptersWithAcceptChangesDuringUpdate.CopyTo(adapters);
                    for (int i = 0; i < adapters.Length; i++)
                    {
                        DataAdapter adapter = adapters[i];
                        adapter.AcceptChangesDuringUpdate = true;
                    }
                }
            }
            return result;
        }

        #endregion Update

        #region Helper methods

        /// <summary>
        /// Sort self-referenced table's rows.
        /// </summary>
        /// <typeparam name="R">The type of the data row.</typeparam>
        /// <param name="rows">The array of rows to sort.</param>
        /// <param name="relation">The data relation defining the parent-child relationship.</param>
        /// <param name="childFirst">Indicates whether child rows should be processed before parent rows.</param>
        protected virtual void SortSelfReferenceRows<R>(R[] rows, DataRelation relation, bool childFirst)
            where R : DataRow
        {
            Array.Sort(rows, new SelfReferenceComparer<R>(relation, childFirst));
        }

        /// <summary>
        /// Check if the input database matches the TableAdapter's connection
        /// </summary>
        /// <param name="inputDb">The database to compare with the TableAdapter's connection.</param>
        /// <returns>True if the input database matches the TableAdapter's connection; otherwise, false.</returns>
        private bool MatchTableAdapterConnection(DbBase inputDb)
        {
            if (inputDb == null)
                return false;
            else
                return inputDb.Equals(_db);
        }

        /// <summary>
        /// Check if the input connection matches the TableAdapter's connection.
        /// </summary>
        /// <param name="inputConnection">The connection to compare with the TableAdapter's connection.</param>
        /// <returns>True if the input connection matches the TableAdapter's connection; otherwise, false.</returns>
        protected virtual bool MatchTableAdapterConnection(IDbConnection inputConnection)
        {
            if (inputConnection == null) // this.Connection is never null
                return false;
            else if (string.Equals(Connection.ConnectionString, inputConnection.ConnectionString,
                StringComparison.Ordinal))
                return true;
            else
                return false;
        }

        #endregion Helper methods

        #region Enums

        /// <summary>
        /// Scope of updates.
        /// </summary>
        public enum Scope
        {
            None = 0,
            DataNoMMPolygonsHistory = 1,
            Data = 2,
            Lookup = 3,
            AllButMMPolygonsHistory = 4,
            All = 5
        }

        /// <summary>
        ///Update Order Option.
        ///</summary>
        public enum UpdateOrderOption
        {
            InsertUpdateDelete = 0,
            UpdateInsertDelete = 1
        }

        #endregion Enums

        #region Classes

        /// <summary>
        /// Used to sort self-referenced table's rows.
        ///</summary>
        private class SelfReferenceComparer<R> : object, IComparer<R>
            where R : DataRow
        {
            private DataRelation _relation;

            private int _childFirst;

            /// <summary>
            /// Initializes a new instance of the SelfReferenceComparer class.
            /// </summary>
            /// <param name="relation">The data relation defining the parent-child relationship.</param>
            /// <param name="childFirst">Indicates whether child rows should be processed before parent rows.</param>
            internal SelfReferenceComparer(DataRelation relation, bool childFirst)
            {
                _relation = relation;
                if (childFirst)
                {
                    _childFirst = -1;
                }
                else
                {
                    _childFirst = 1;
                }
            }

            /// <summary>
            /// Determines if one row is a child and the other is a parent in the self-referenced relation.
            /// </summary>
            /// <param name="child">The potential child row.</param>
            /// <param name="parent">The potential parent row.</param>
            /// <returns>True if the first row is a child of the second row; otherwise, false.</returns>
            private bool IsChildAndParent(R child, R parent)
            {
                Debug.Assert(child != null);
                Debug.Assert(parent != null);
                DataRow newParent = child.GetParentRow(_relation, DataRowVersion.Default);
                for (
                ; newParent != null
                            && ReferenceEquals(newParent, child) == false
                            && ReferenceEquals(newParent, parent) == false;
                )
                {
                    newParent = newParent.GetParentRow(_relation, DataRowVersion.Default);
                }
                if (newParent == null)
                {
                    for (newParent = child.GetParentRow(_relation, DataRowVersion.Original); newParent != null
                                && ReferenceEquals(newParent, child) == false
                                && ReferenceEquals(newParent, parent) == false;
                    )
                    {
                        newParent = newParent.GetParentRow(_relation, DataRowVersion.Original);
                    }
                }
                if (ReferenceEquals(newParent, parent))
                {
                    return true;
                }
                return false;
            }

            /// <summary>
            /// Compares two rows.
            /// </summary>
            /// <param name="row1">The first row to compare.</param>
            /// <param name="row2">The second row to compare.</param>
            /// <returns>A signed integer that indicates the relative values of the rows.</returns>
            public int Compare(R row1, R row2)
            {
                if (ReferenceEquals(row1, row2))
                {
                    return 0;
                }
                if (row1 == null)
                {
                    return -1;
                }
                if (row2 == null)
                {
                    return 1;
                }

                // Is row1 the child or grandchild of row2
                if (IsChildAndParent(row1, row2))
                {
                    return _childFirst;
                }

                // Is row2 the child or grandchild of row1
                if (IsChildAndParent(row2, row1))
                {
                    return -1 * _childFirst;
                }
                return 0;
            }
        }

        #endregion Classes
    }
}