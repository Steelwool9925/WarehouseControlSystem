{{/*
Chart name, overridable via nameOverride.
*/}}
{{- define "warehouse-control.name" -}}
{{- default .Chart.Name .Values.nameOverride | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/*
Base name every resource is built from. Follows the standard `helm create` convention: if the
release name already contains the chart name, don't repeat it.
*/}}
{{- define "warehouse-control.fullname" -}}
{{- if .Values.fullnameOverride -}}
{{- .Values.fullnameOverride | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- $name := default .Chart.Name .Values.nameOverride -}}
{{- if contains $name .Release.Name -}}
{{- .Release.Name | trunc 63 | trimSuffix "-" -}}
{{- else -}}
{{- printf "%s-%s" .Release.Name $name | trunc 63 | trimSuffix "-" -}}
{{- end -}}
{{- end -}}
{{- end -}}

{{/*
The API's own resource name — every template that names or selects the API deployment/service
goes through this one place.
*/}}
{{- define "warehouse-control.api.fullname" -}}
{{- printf "%s-api" (include "warehouse-control.fullname" .) | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/*
The web (UI) resource name, same reasoning as above.
*/}}
{{- define "warehouse-control.web.fullname" -}}
{{- printf "%s-web" (include "warehouse-control.fullname" .) | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "warehouse-control.chart" -}}
{{- printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{/*
Labels shared by every resource in the chart.
*/}}
{{- define "warehouse-control.labels" -}}
helm.sh/chart: {{ include "warehouse-control.chart" . }}
{{ include "warehouse-control.selectorLabels" . }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
{{- if .Chart.AppVersion }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
{{- end }}
{{- end -}}

{{/*
Base selector labels, extended per-component below so the API and web pods never collide.
*/}}
{{- define "warehouse-control.selectorLabels" -}}
app.kubernetes.io/name: {{ include "warehouse-control.name" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "warehouse-control.api.labels" -}}
{{ include "warehouse-control.labels" . }}
app.kubernetes.io/component: api
{{- end -}}

{{- define "warehouse-control.api.selectorLabels" -}}
{{ include "warehouse-control.selectorLabels" . }}
app.kubernetes.io/component: api
{{- end -}}

{{- define "warehouse-control.web.labels" -}}
{{ include "warehouse-control.labels" . }}
app.kubernetes.io/component: web
{{- end -}}

{{- define "warehouse-control.web.selectorLabels" -}}
{{ include "warehouse-control.selectorLabels" . }}
app.kubernetes.io/component: web
{{- end -}}

{{/*
Renders an image reference from a {repository, tag, digest} value block, preferring the digest
once CI has one so the running pod is pinned to the exact bytes that were scanned and pushed.
*/}}
{{- define "warehouse-control.image" -}}
{{- if .digest -}}
{{- printf "%s@%s" .repository .digest -}}
{{- else -}}
{{- printf "%s:%s" .repository (.tag | default "latest") -}}
{{- end -}}
{{- end -}}
